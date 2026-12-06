using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace LivelyDesk.Services;

public sealed record UpdateInfo(
    Version LatestVersion,
    string TagName,
    string DownloadUrl,
    string ReleaseNotes,
    string HtmlUrl);

/// <summary>
/// Built-in 1-click GitHub Releases Online Auto-Updater.
/// Checks latest release, streams ZIP with progress, extracts, swaps files cleanly via detached updater script,
/// preserves %AppData%\LivelyDesk\settings.json, and automatically relaunches the updated app!
/// </summary>
public static class AutoUpdater
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/nuochyancinengontuyet/LivelyDesk/releases/latest";

    private static readonly HttpClient Http = CreateHttpClient();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, StringBuilder? packageFullName);

    /// <summary>
    /// Returns true when running as a packaged Microsoft Store (MSIX) app, false for standalone Portable ZIP.
    /// </summary>
    public static bool IsRunningAsMsixPackage { get; } = DetectMsixPackage();

    private static bool DetectMsixPackage()
    {
        try
        {
            int length = 0;
            int result = GetCurrentPackageFullName(ref length, null);
            // ERROR_INSUFFICIENT_BUFFER (122) or ERROR_SUCCESS (0) means running inside an MSIX package
            return result == 0 || result == 122;
        }
        catch
        {
            return false;
        }
    }

    public static void OpenMicrosoftStoreUpdates()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-windows-store://downloadsandupdates",
                UseShellExecute = true
            });
        }
        catch { }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "LivelyDesk-AutoUpdater/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        return client;
    }

    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(1, 3, 0);
        }
    }

    public static string CurrentVersionTag => $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";

    public static async Task<UpdateInfo?> CheckForUpdateAsync()
    {
        try
        {
            using var resp = await Http.GetAsync(LatestReleaseApiUrl);
            if (!resp.IsSuccessStatusCode) return null;

            string json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tagName = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "") : "";
            string notes = root.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? "") : "";
            string htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? (urlEl.GetString() ?? "") : "";

            if (!TryParseTagVersion(tagName, out var latestVersion))
                return null;

            if (latestVersion <= CurrentVersion)
                return null;

            string downloadUrl = "";
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = asset.TryGetProperty("browser_download_url", out var dlEl) ? (dlEl.GetString() ?? "") : "";
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(downloadUrl))
                return null;

            return new UpdateInfo(latestVersion, tagName, downloadUrl, notes, htmlUrl);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<bool> DownloadAndApplyUpdateAsync(UpdateInfo info, IProgress<int>? progress = null)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "LivelyDesk_Update");
        string zipPath = Path.Combine(tempRoot, "update.zip");
        string extractDir = Path.Combine(tempRoot, "extracted");

        try
        {
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
            Directory.CreateDirectory(tempRoot);

            // 1. Download portable ZIP with live progress
            using (var resp = await Http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                long totalBytes = resp.Content.Headers.ContentLength ?? -1;
                await using var netStream = await resp.Content.ReadAsStreamAsync();
                await using var fileStream = File.Create(zipPath);

                byte[] buffer = new byte[65536];
                long readTotal = 0;
                int bytesRead;
                int lastReported = -1;

                while ((bytesRead = await netStream.ReadAsync(buffer)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead));
                    readTotal += bytesRead;
                    if (totalBytes > 0)
                    {
                        int pct = (int)Math.Clamp(readTotal * 100 / totalBytes, 0, 100);
                        if (pct != lastReported)
                        {
                            lastReported = pct;
                            progress?.Report(pct);
                        }
                    }
                }
            }

            progress?.Report(100);

            // 2. Extract update ZIP cleanly
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

            string? currentExe = Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrEmpty(currentExe)) return false;

            string exeDir = Path.GetDirectoryName(currentExe)!;
            string sourceAppDir = Directory.Exists(Path.Combine(extractDir, "LivelyDesk_App"))
                ? Path.Combine(extractDir, "LivelyDesk_App")
                : extractDir;

            bool isNestedInAppFolder = string.Equals(
                Path.GetFileName(exeDir), "LivelyDesk_App", StringComparison.OrdinalIgnoreCase);
            string parentRoot = isNestedInAppFolder ? (Directory.GetParent(exeDir)?.FullName ?? exeDir) : exeDir;

            // 3. Generate detached updater batch script that waits for exit, copies new files, and relaunches!
            string scriptPath = Path.Combine(tempRoot, "apply_update.bat");
            var sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("chcp 65001 >nul");
            sb.AppendLine("ping -n 3 127.0.0.1 >nul");
            sb.AppendLine("taskkill /F /IM LivelyDesk.exe >nul 2>&1");
            sb.AppendLine("ping -n 2 127.0.0.1 >nul");
            sb.AppendLine($"xcopy /E /Y /Q \"{sourceAppDir}\\*\" \"{exeDir}\\\" >nul 2>&1");
            if (isNestedInAppFolder)
            {
                sb.AppendLine($"copy /Y \"{extractDir}\\Launch_LivelyDesk.bat\" \"{parentRoot}\\\" >nul 2>&1");
                sb.AppendLine($"copy /Y \"{extractDir}\\Stop_LivelyDesk.bat\" \"{parentRoot}\\\" >nul 2>&1");
            }
            sb.AppendLine($"reg add \"HKCU\\Software\\Microsoft\\DirectX\\UserGpuPreferences\" /v \"{currentExe}\" /t REG_SZ /d \"GpuPreference=2;\" /f >nul 2>&1");
            sb.AppendLine($"start \"\" \"{currentExe}\"");
            sb.AppendLine($"rd /S /Q \"{tempRoot}\" >nul 2>&1");

            File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/C \"\"{scriptPath}\"\"",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryParseTagVersion(string tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        string cleaned = tag.Trim().TrimStart('v', 'V');
        int dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0) cleaned = cleaned[..dashIdx];
        if (Version.TryParse(cleaned, out var parsed))
        {
            version = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build));
            return true;
        }
        return false;
    }
}
