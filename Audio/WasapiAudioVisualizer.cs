using System.Runtime.InteropServices;

namespace LivelyDesk.Audio;

/// <summary>
/// Pure C# WASAPI Loopback Audio Capture + 512-point Radix-2 FFT Spectrum Analyzer.
/// Zero external NuGet dependencies — captures system audio (Spotify, YouTube, Games, etc.).
/// </summary>
public sealed class WasapiAudioVisualizer : IDisposable
{
    public const int BandCount = 48;
    private const int FftSize = 512;

    private readonly float[] _bands = new float[BandCount];
    private readonly float[] _ringBuffer = new float[FftSize];
    private readonly double[] _fftReal = new double[FftSize];
    private readonly double[] _fftImag = new double[FftSize];
    private readonly double[] _hannWindow = new double[FftSize];
    private readonly object _lock = new();

    private int _ringWritePos;
    private Thread? _captureThread;
    private volatile bool _running;
    private volatile float _bassEnergy;
    private volatile bool _isAudioActive;

    public float BassEnergy => _bassEnergy;
    public bool IsAudioActive => _isAudioActive;

    public WasapiAudioVisualizer()
    {
        for (int i = 0; i < FftSize; i++)
        {
            _hannWindow[i] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (FftSize - 1)));
        }
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        _captureThread = new Thread(CaptureLoop)
        {
            IsBackground = true,
            Name = "WASAPI-Loopback"
        };
        _captureThread.SetApartmentState(ApartmentState.MTA);
        _captureThread.Start();
    }

    public void CopyBands(float[] destination)
    {
        lock (_lock)
        {
            int len = Math.Min(destination.Length, _bands.Length);
            Array.Copy(_bands, destination, len);
        }
    }

    private void CaptureLoop()
    {
        while (_running)
        {
            try
            {
                RunWasapiSession();
            }
            catch
            {
                // Audio device changed or unavailable — decay and retry
                DecayBands();
                Thread.Sleep(800);
            }
        }
    }

    private void RunWasapiSession()
    {
        var enumeratorType = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
        if (enumeratorType == null)
        {
            Thread.Sleep(1000);
            return;
        }

        var enumerator = (IMMDeviceEnumerator?)Activator.CreateInstance(enumeratorType);
        if (enumerator == null)
        {
            Thread.Sleep(1000);
            return;
        }

        IMMDevice? device = null;
        IAudioClient? audioClient = null;
        IAudioCaptureClient? captureClient = null;
        IntPtr formatPtr = IntPtr.Zero;

        try
        {
            int hr = enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out device);
            if (hr != 0 || device == null)
            {
                Thread.Sleep(1000);
                return;
            }

            Guid iidAudioClient = typeof(IAudioClient).GUID;
            hr = device.Activate(ref iidAudioClient, 23 /* CLSCTX_ALL */, IntPtr.Zero, out object audioClientObj);
            if (hr != 0 || audioClientObj is not IAudioClient ac)
            {
                Thread.Sleep(1000);
                return;
            }
            audioClient = ac;

            hr = audioClient.GetMixFormat(out formatPtr);
            if (hr != 0 || formatPtr == IntPtr.Zero)
            {
                Thread.Sleep(1000);
                return;
            }

            var format = Marshal.PtrToStructure<WAVEFORMATEX>(formatPtr);
            int channels = Math.Max(1, (int)format.nChannels);
            int sampleRate = Math.Max(8000, (int)format.nSamplesPerSec);
            int bitsPerSample = format.wBitsPerSample;
            bool isFloat = format.wFormatTag == 3 || (format.wFormatTag == 0xFFFE && bitsPerSample == 32);

            const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
            long bufferDuration = 500_000; // 50ms in 100-ns units
            hr = audioClient.Initialize(0 /* Shared */, AUDCLNT_STREAMFLAGS_LOOPBACK, bufferDuration, 0, formatPtr, IntPtr.Zero);
            if (hr != 0)
            {
                Thread.Sleep(1000);
                return;
            }

            Guid iidCapture = typeof(IAudioCaptureClient).GUID;
            hr = audioClient.GetService(ref iidCapture, out object captureObj);
            if (hr != 0 || captureObj is not IAudioCaptureClient cc)
            {
                Thread.Sleep(1000);
                return;
            }
            captureClient = cc;

            hr = audioClient.Start();
            if (hr != 0)
            {
                Thread.Sleep(1000);
                return;
            }

            float[] floatScratch = new float[4096];
            short[] shortScratch = new short[4096];

            while (_running)
            {
                hr = captureClient.GetNextPacketSize(out uint packetFrames);
                if (hr != 0) break;

                if (packetFrames == 0)
                {
                    DecayBands();
                    Thread.Sleep(6);
                    continue;
                }

                bool gotAudio = false;
                while (packetFrames > 0 && _running)
                {
                    hr = captureClient.GetBuffer(out IntPtr dataPtr, out uint numFrames, out uint flags, out _, out _);
                    if (hr != 0) break;

                    try
                    {
                        bool silent = (flags & 0x2) != 0; // AUDCLNT_BUFFERFLAGS_SILENT
                        if (!silent && dataPtr != IntPtr.Zero && numFrames > 0)
                        {
                            int totalSamples = (int)numFrames * channels;
                            if (isFloat)
                            {
                                if (floatScratch.Length < totalSamples)
                                    floatScratch = new float[totalSamples];
                                Marshal.Copy(dataPtr, floatScratch, 0, totalSamples);
                                for (int f = 0; f < numFrames; f++)
                                {
                                    float mono = 0f;
                                    int baseIdx = f * channels;
                                    for (int c = 0; c < channels; c++)
                                        mono += floatScratch[baseIdx + c];
                                    mono /= channels;
                                    _ringBuffer[_ringWritePos] = mono;
                                    _ringWritePos = (_ringWritePos + 1) % FftSize;
                                }
                                gotAudio = true;
                            }
                            else if (bitsPerSample == 16)
                            {
                                if (shortScratch.Length < totalSamples)
                                    shortScratch = new short[totalSamples];
                                Marshal.Copy(dataPtr, shortScratch, 0, totalSamples);
                                for (int f = 0; f < numFrames; f++)
                                {
                                    float mono = 0f;
                                    int baseIdx = f * channels;
                                    for (int c = 0; c < channels; c++)
                                        mono += shortScratch[baseIdx + c] / 32768f;
                                    mono /= channels;
                                    _ringBuffer[_ringWritePos] = mono;
                                    _ringWritePos = (_ringWritePos + 1) % FftSize;
                                }
                                gotAudio = true;
                            }
                        }
                    }
                    finally
                    {
                        captureClient.ReleaseBuffer(numFrames);
                    }

                    hr = captureClient.GetNextPacketSize(out packetFrames);
                    if (hr != 0) break;
                }

                if (gotAudio)
                {
                    ComputeSpectrum(sampleRate);
                }
                else
                {
                    DecayBands();
                }

                Thread.Sleep(6);
            }

            audioClient.Stop();
        }
        finally
        {
            if (formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPtr);
            if (captureClient != null) Marshal.ReleaseComObject(captureClient);
            if (audioClient != null) Marshal.ReleaseComObject(audioClient);
            if (device != null) Marshal.ReleaseComObject(device);
            Marshal.ReleaseComObject(enumerator);
        }
    }

    private void ComputeSpectrum(int sampleRate)
    {
        for (int i = 0; i < FftSize; i++)
        {
            int idx = (_ringWritePos + i) % FftSize;
            _fftReal[i] = _ringBuffer[idx] * _hannWindow[i];
            _fftImag[i] = 0.0;
        }

        Fft(_fftReal, _fftImag);

        int half = FftSize / 2;
        double minFreq = 45.0;
        double maxFreq = Math.Min(14000.0, sampleRate / 2.0);
        double logMin = Math.Log(minFreq);
        double logMax = Math.Log(maxFreq);
        double freqPerBin = (double)sampleRate / FftSize;

        float bassSum = 0f;
        float totalEnergy = 0f;

        lock (_lock)
        {
            for (int b = 0; b < BandCount; b++)
            {
                double f0 = Math.Exp(logMin + (logMax - logMin) * b / BandCount);
                double f1 = Math.Exp(logMin + (logMax - logMin) * (b + 1) / BandCount);

                int bin0 = Math.Clamp((int)Math.Floor(f0 / freqPerBin), 1, half - 1);
                int bin1 = Math.Clamp((int)Math.Ceiling(f1 / freqPerBin), bin0, half - 1);

                double magSum = 0;
                int count = 0;
                for (int k = bin0; k <= bin1; k++)
                {
                    double mag = Math.Sqrt(_fftReal[k] * _fftReal[k] + _fftImag[k] * _fftImag[k]) / (FftSize * 0.25);
                    magSum += mag;
                    count++;
                }

                double avgMag = count > 0 ? magSum / count : 0;
                // Gentle perceptual boost for higher frequencies
                double tilt = 1.0 + (b / (double)BandCount) * 1.4;
                float target = (float)Math.Clamp(Math.Pow(avgMag * tilt * 3.8, 0.72), 0.0, 1.0);

                // Smooth attack / release
                float current = _bands[b];
                _bands[b] = target > current
                    ? current + (target - current) * 0.52f
                    : current * 0.84f;

                if (b < 6) bassSum += _bands[b];
                totalEnergy += _bands[b];
            }
        }

        _bassEnergy = Math.Clamp(bassSum / 6f, 0f, 1f);
        _isAudioActive = totalEnergy > 0.15f;
    }

    private void DecayBands()
    {
        float total = 0f;
        lock (_lock)
        {
            for (int i = 0; i < BandCount; i++)
            {
                _bands[i] *= 0.86f;
                if (_bands[i] < 0.004f) _bands[i] = 0f;
                total += _bands[i];
            }
        }
        _bassEnergy *= 0.85f;
        _isAudioActive = total > 0.12f;
    }

    private static void Fft(double[] real, double[] imag)
    {
        int n = real.Length;
        int j = 0;
        for (int i = 0; i < n; i++)
        {
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
            int m = n >> 1;
            while (m >= 1 && j >= m)
            {
                j -= m;
                m >>= 1;
            }
            j += m;
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2.0 * Math.PI / len;
            double wlenRe = Math.Cos(ang);
            double wlenIm = Math.Sin(ang);
            int halfLen = len >> 1;

            for (int i = 0; i < n; i += len)
            {
                double wRe = 1.0;
                double wIm = 0.0;
                for (int k = 0; k < halfLen; k++)
                {
                    double uRe = real[i + k];
                    double uIm = imag[i + k];
                    double vRe = real[i + k + halfLen] * wRe - imag[i + k + halfLen] * wIm;
                    double vIm = real[i + k + halfLen] * wIm + imag[i + k + halfLen] * wRe;

                    real[i + k] = uRe + vRe;
                    imag[i + k] = uIm + vIm;
                    real[i + k + halfLen] = uRe - vRe;
                    imag[i + k + halfLen] = uIm - vIm;

                    double nextWRe = wRe * wlenRe - wIm * wlenIm;
                    wIm = wRe * wlenIm + wIm * wlenRe;
                    wRe = nextWRe;
                }
            }
        }
    }

    public void Dispose()
    {
        _running = false;
        _captureThread?.Join(500);
    }

    #region WASAPI COM Interfaces

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig]
        int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
        [PreserveSig]
        int GetBufferSize(out uint pNumBufferFrames);
        [PreserveSig]
        int GetStreamLatency(out long phnsLatency);
        [PreserveSig]
        int GetCurrentPadding(out uint pNumPaddingFrames);
        [PreserveSig]
        int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        [PreserveSig]
        int GetMixFormat(out IntPtr ppDeviceFormat);
        [PreserveSig]
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        [PreserveSig]
        int Start();
        [PreserveSig]
        int Stop();
        [PreserveSig]
        int Reset();
        [PreserveSig]
        int SetEventHandle(IntPtr eventHandle);
        [PreserveSig]
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        [PreserveSig]
        int ReleaseBuffer(uint numFramesRead);
        [PreserveSig]
        int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }

    #endregion
}
