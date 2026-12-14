using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SteamLuaManager.Services;

/// <summary>
/// 读取 Steam 内置浏览器（CEF）的扩展注册信息，判断入库扩展是否已安装并启用。
///
/// 在 Steam 默认 CEF 用户目录的 Preferences 和 Secure Preferences 中只读查询。
/// </summary>
public interface IExtensionStateService
{
    /// <summary>
    /// 查询扩展当前状态。
    /// 优先匹配扩展所在目录，也识别安装在不同路径下的同一份扩展副本。
    /// </summary>
    ExtensionInstallState Query(string? extensionPath);
}

public sealed record ExtensionInstallState(
    bool Installed,
    bool Enabled,
    string? InstallPath,
    string? Name,
    string? Version);

public sealed class ExtensionStateService : IExtensionStateService
{
    private static readonly ExtensionInstallState Missing = new(false, false, null, null, null);
    private static readonly string[] PreferenceFiles = ["Secure Preferences", "Preferences"];

    public ExtensionInstallState Query(string? extensionPath)
    {
        if (string.IsNullOrWhiteSpace(extensionPath)) return Missing;

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData)) return Missing;

        var profile = Path.Combine(localAppData, "Steam", "htmlcache", "Default");
        return QueryProfile(profile, extensionPath);
    }

    internal static ExtensionInstallState QueryProfile(string profile, string extensionPath)
    {
        var expected = NormalizePath(extensionPath);
        ExtensionInstallState? copiedExtension = null;
        foreach (var fileName in PreferenceFiles)
        {
            var file = Path.Combine(profile, fileName);
            try
            {
                if (!File.Exists(file)) continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (!TryGetObject(doc.RootElement, "extensions", out var extensions) ||
                    !TryGetObject(extensions, "settings", out var settings))
                    continue;

                foreach (var registration in settings.EnumerateObject())
                {
                    var entry = registration.Value;
                    var registeredPath = GetString(entry, "path");
                    if (string.IsNullOrWhiteSpace(registeredPath) || !Path.IsPathFullyQualified(registeredPath))
                        continue;
                    string path;
                    try { path = NormalizePath(registeredPath); }
                    catch (ArgumentException) { continue; }
                    catch (NotSupportedException) { continue; }
                    var match = string.Equals(path, expected, StringComparison.OrdinalIgnoreCase);
                    if (!match && (copiedExtension != null || !IsSameExtension(expected, path))) continue;

                    var manifest = ReadManifest(path);
                    if (manifest is not { } identity) continue;
                    var state = new ExtensionInstallState(true, IsEnabled(entry), path, identity.Name, identity.Version);
                    if (match) return state;
                    copiedExtension = state;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                LogService.Warn(L.Get("LogCat_Settings"), $"读取 Steam 扩展状态失败: {ex.Message}");
            }
        }

        return copiedExtension ?? Missing;
    }

    private static bool IsEnabled(JsonElement entry)
    {
        if (entry.TryGetProperty("state", out var oldState) &&
            oldState.ValueKind == JsonValueKind.Number && oldState.TryGetInt32(out var legacyState) && legacyState != 1)
            return false;

        if (!entry.TryGetProperty("disable_reasons", out var reasons)) return true;
        return reasons.ValueKind switch
        {
            JsonValueKind.Array => reasons.GetArrayLength() == 0,
            JsonValueKind.Number => reasons.TryGetInt32(out var bitmask) && bitmask == 0,
            JsonValueKind.Null => true,
            _ => false
        };
    }

    private static bool IsSameExtension(string expected, string installed)
    {
        var source = ReadManifest(expected);
        var candidate = ReadManifest(installed);
        if (source is not { } a || candidate is not { } b ||
            !string.Equals(a.Name, b.Name, StringComparison.Ordinal) ||
            !string.Equals(a.Worker, b.Worker, StringComparison.Ordinal)) return false;

        // 同名扩展不足以认定为同一插件，只有副本中的入口脚本也相同才匹配。
        try
        {
            if (string.IsNullOrEmpty(a.Worker) || a.Worker != Path.GetFileName(a.Worker)) return false;
            return File.ReadAllBytes(Path.Combine(expected, a.Worker))
                .AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(installed, a.Worker)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static (string Name, string? Version, string? Worker)? ReadManifest(string directory)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "manifest.json")));
            var root = doc.RootElement;
            var name = GetString(root, "name");
            if (string.IsNullOrWhiteSpace(name)) return null;
            var worker = TryGetObject(root, "background", out var background) ? GetString(background, "service_worker") : null;
            return (name, GetString(root, "version"), worker);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static bool TryGetObject(JsonElement root, string name, out JsonElement value)
    {
        value = default;
        return root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;
    }

    private static string? GetString(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String
            ? field.GetString() : null;

    private static string NormalizePath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
