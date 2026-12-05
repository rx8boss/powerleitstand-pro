using System.Text.RegularExpressions;

namespace PowerControlProWpf;

// Save both languages in backups and use the same text for the GitHub release.
internal static class AppReleaseNotes
{
    internal const string German = """
        Neu in Version 1.1.10

        • **Geplante Aufgaben** Aufgaben suchen und filtern. Eigene unterstützte Aufgaben mit Administratorrechten bearbeiten, als XML sichern und nach Bestätigung löschen.
        • **Datenschutz-Tools** O&O ShutUp10++ nach offiziellem Download und Signaturprüfung lokal öffnen. Win11Debloat 2026.10.30 ist offline eingebettet und kann auf neuere stabile Releases prüfen.
        • **Updates und Sicherungen** Kanäle für stabile Versionen, Hotfixes und Betas, Versionshinweise und bis zu acht Programmsicherungen.
        • **Anzeige** Neon auf allen vier Seiten, stabilere Timer-Schrift und automatische Erkennung mehrerer GPUs. Temperaturen werden angezeigt, sofern Sensorwerte verfügbar sind.
        • **Programme** Schnellere Liste installierter Programme und Windows-Apps, getrennte Filter und ein gemeinsamer Deinstallationsdialog.
        • **Portable EXE** Die benötigte .NET-Desktoplaufzeit ist enthalten.
        """;

    internal const string English = """
        New in version 1.1.10

        • **Scheduled tasks** Search and filter tasks. With administrator privileges, edit supported tasks owned by the current user, export them to XML, and delete them after confirmation.
        • **Privacy tools** Open O&O ShutUp10++ locally after the official download and signature check. Win11Debloat 2026.10.30 is bundled for offline use and can check for newer stable releases.
        • **Updates and backups** Channels for stable releases, hotfixes, and betas, release notes, and up to eight application backups.
        • **Display** Neon styling on all four pages, more consistent timer text sizing, and automatic detection of multiple GPUs. Temperatures are shown when sensor readings are available.
        • **Programs** Faster installed programs and Windows apps list, separate filters, and a shared uninstall dialog.
        • **Portable EXE** The required .NET desktop runtime is included.
        """;

    internal const string Current = "## Deutsch\n" + German + "\n\n## English\n" + English;

    internal static string Select(string notes, bool english, bool includeFallbackNotice = true)
    {
        if (string.IsNullOrWhiteSpace(notes)) return !includeFallbackNotice ? ""
            : english ? "No release notes stored for this version." : "Für diese Version sind keine Versionshinweise hinterlegt.";
        var headings = Regex.Matches(notes, @"(?im)^#{1,3}\s*(Deutsch|German|English|Englisch|DE|EN)\s*\r?$");
        foreach (Match heading in headings)
        {
            var language = heading.Groups[1].Value.ToLowerInvariant();
            var isEnglish = language is "english" or "englisch" or "en";
            if (isEnglish != english) continue;
            var next = headings.Cast<Match>().FirstOrDefault(m => m.Index > heading.Index);
            var start = heading.Index + heading.Length;
            var selected = notes[start..(next?.Index ?? notes.Length)].Trim();
            if (selected.Length > 0) return selected;
        }
        if (!includeFallbackNotice) return notes.Trim();
        return (english ? "A translation is not available for this release. Original release notes:\n\n"
            : "Für diese Veröffentlichung fehlt eine Übersetzung. Original-Versionshinweise:\n\n") + notes.Trim();
    }
}
