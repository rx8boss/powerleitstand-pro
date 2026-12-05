using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PowerControlProWpf;

internal static class Win11DebloatPackage
{
    internal const string Version = "2026.10.30";
    private const string ResourceName = "PowerControlProWpf.Win11Debloat-offline.zip";
    private const string ExpectedSha256 = "6830BF501D2740C3317133AC0ECDC2A3AB80ED7F6C83E7F0F20DC66AFBF758A7";
    private const string ReleasePath = "/Raphire/Win11Debloat/releases/download/";
    private const int MaxArchive = 24 * 1024 * 1024;
    private const long MaxExpanded = 128L * 1024 * 1024;
    private static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "api.github.com", "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com"
    };
    private static readonly string[] RequiredFiles =
    [
        "Win11Debloat.ps1", "LICENSE", "Config/Apps.json", "Config/DefaultSettings.json", "Config/Features.json",
        "Schemas/MainWindow.xaml", "Schemas/SharedStyles.xaml", "Scripts/GUI/Show-MainWindow.ps1"
    ];
    private static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Power Control PRO", "Tools", "Win11Debloat");
    private static string Cache => Path.Combine(Root, "Releases");

    internal sealed record Release(string Version, Uri Archive, Uri Checksums);
    internal sealed record Launch(string Directory, string Script, string Version);

    internal static async Task<Release?> FindUpdateAsync(CancellationToken token)
    {
        var bytes = await CatalogWeb.ReadAsync(new("https://api.github.com/repos/Raphire/Win11Debloat/releases/latest"), Hosts, 1024 * 1024, token);
        using var json = JsonDocument.Parse(bytes);
        var release = json.RootElement;
        var tag = release.GetProperty("tag_name").GetString() ?? "";
        if (!IsVersion(tag) || release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("Kein gültiges stabiles Win11Debloat-Release gefunden.");
        if (string.CompareOrdinal(tag, await Task.Run(LocalVersion, token)) <= 0) return null;
        return new Release(tag, FindAsset("Win11Debloat.zip"), FindAsset("SHA256SUMS"));

        Uri FindAsset(string name)
        {
            foreach (var asset in release.GetProperty("assets").EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != name) continue;
                if (Uri.TryCreate(asset.GetProperty("browser_download_url").GetString(), UriKind.Absolute, out var uri)
                    && CatalogWeb.IsAllowed(uri, Hosts) && uri.IdnHost == "github.com"
                    && uri.AbsolutePath == ReleasePath + tag + "/" + name && uri.Query.Length == 0 && uri.Fragment.Length == 0)
                    return uri;
            }
            throw new InvalidDataException($"Offizielle Release-Datei fehlt: {name}");
        }
    }

    internal static async Task SaveUpdateAsync(Release release, CancellationToken token)
    {
        var sums = Encoding.UTF8.GetString(await CatalogWeb.ReadAsync(release.Checksums, Hosts, 64 * 1024, token));
        var hashes = sums.Split('\n')
            .Select(line => Regex.Match(line.Trim(), @"^([a-fA-F0-9]{64})[ \t]+\*?Win11Debloat\.zip$"))
            .Where(match => match.Success).ToArray();
        if (hashes.Length != 1) throw new InvalidDataException("Die veröffentlichte Win11Debloat-Prüfsumme fehlt oder ist mehrdeutig.");
        var digest = hashes[0].Groups[1].Value.ToUpperInvariant();
        var bytes = await CatalogWeb.ReadAsync(release.Archive, Hosts, MaxArchive, token);
        await Task.Run(() =>
        {
            Verify(bytes, digest);
            var checkedLaunch = Extract(bytes, release.Version, token);
            Cleanup(checkedLaunch);
        }, token);

        Directory.CreateDirectory(Cache);
        var destination = Path.Combine(Cache, release.Version + "-" + digest + ".zip");
        var partial = Path.Combine(Cache, Guid.NewGuid().ToString("N") + ".partial");
        try
        {
            await File.WriteAllBytesAsync(partial, bytes, token);
            token.ThrowIfCancellationRequested();
            File.Move(partial, destination, overwrite: true);
        }
        finally { File.Delete(partial); }
    }

    internal static string LocalVersion() => ReadLocal()?.Version ?? Version;

    internal static Launch PrepareLaunch(CancellationToken token)
    {
        var local = ReadLocal();
        if (local is { } package)
        {
            try { return Extract(package.Bytes, package.Version, token); }
            catch (Exception e) when (e is IOException or InvalidDataException) { }
        }
        using var embedded = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new FileNotFoundException("Das eingebettete Win11Debloat-Paket fehlt.");
        using var stream = new MemoryStream();
        embedded.CopyTo(stream);
        var bytes = stream.ToArray();
        Verify(bytes, ExpectedSha256);
        return Extract(bytes, Version, token);
    }

    private static (string Version, byte[] Bytes)? ReadLocal()
    {
        if (!Directory.Exists(Cache)) return null;
        try
        {
            foreach (var path in Directory.EnumerateFiles(Cache, "*.zip").OrderByDescending(Path.GetFileName, StringComparer.Ordinal))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (name.Length != 75 || name[10] != '-' || !IsVersion(name[..10])
                    || string.CompareOrdinal(name[..10], Version) <= 0 || !name[11..].All(Uri.IsHexDigit)) continue;
                try
                {
                    if (new FileInfo(path).Length > MaxArchive) continue;
                    var bytes = File.ReadAllBytes(path);
                    Verify(bytes, name[11..]);
                    return (name[..10], bytes);
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static bool IsVersion(string value) =>
        DateOnly.TryParseExact(value, "yyyy.MM.dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static void Verify(byte[] bytes, string digest)
    {
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Die Win11Debloat-Prüfsumme stimmt nicht.");
    }

    private static Launch Extract(byte[] bytes, string version, CancellationToken token)
    {
        using var memory = new MemoryStream(bytes, writable: false);
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
        var scripts = archive.Entries.Where(entry => entry.Name == "Win11Debloat.ps1").ToArray();
        if (scripts.Length != 1 || archive.Entries.Count > 10_000 ||
            archive.Entries.Sum(entry => entry.Length) > MaxExpanded)
            throw new InvalidDataException("Das Win11Debloat-Archiv hat eine ungültige Struktur.");
        var scriptPath = scripts[0].FullName.Replace('\\', '/');
        var prefix = scriptPath[..^scripts[0].Name.Length];
        var staging = Path.Combine(Root, ".run-" + Guid.NewGuid().ToString("N"));
        var result = new Launch(staging, Path.Combine(staging, "Win11Debloat.ps1"), version);
        Directory.CreateDirectory(staging);
        try
        {
            var basePath = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
            foreach (var entry in archive.Entries)
            {
                token.ThrowIfCancellationRequested();
                var name = entry.FullName.Replace('\\', '/');
                if (!name.StartsWith(prefix, StringComparison.Ordinal) || name == prefix) continue;
                var relative = name[prefix.Length..];
                var unixType = (entry.ExternalAttributes >> 16) & 0xF000;
                if (unixType == 0xA000 || relative.Contains(':') || Path.IsPathRooted(relative)
                    || relative.TrimEnd('/').Split('/').Any(part => part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ')))
                    throw new InvalidDataException("Ungültiger Eintrag im Win11Debloat-Paket.");
                var destination = Path.GetFullPath(Path.Combine(staging, relative));
                if (!destination.StartsWith(basePath, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Ungültiger Pfad im Win11Debloat-Paket.");
                if (relative.EndsWith('/')) Directory.CreateDirectory(destination);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    entry.ExtractToFile(destination);
                }
            }
            if (RequiredFiles.Any(file => !File.Exists(Path.Combine(staging, file))))
                throw new InvalidDataException("Das Win11Debloat-Paket ist unvollständig.");
            return result;
        }
        catch
        {
            Cleanup(result);
            throw;
        }
    }

    internal static void Cleanup(Launch launch)
    {
        var full = Path.GetFullPath(launch.Directory);
        if (!string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(Root), StringComparison.OrdinalIgnoreCase)
            || !Path.GetFileName(full).StartsWith(".run-", StringComparison.Ordinal)) return;
        try { Directory.Delete(full, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
