using System.Text.RegularExpressions;

namespace PowerControlProWpf;

// Save both languages in backups and use the same text for the GitHub release.
internal static class AppReleaseNotes
{
    internal const string German = """
        Neu in Version 1.1.11

        • **Feedback** Die neue Schaltfläche in der Fußleiste öffnet eine kurze Anleitung zur GitHub-Anmeldung.
        • **Fehler melden** Die App übernimmt die eingegebenen Angaben in das GitHub-Formular. Ein optionaler Protokollauszug kann vorher geprüft und bearbeitet werden.
        • **Anhänge** Vollständige Protokolle und Screenshots lassen sich nach der Prüfung direkt auf GitHub hinzufügen.
        """;

    internal const string English = """
        New in version 1.1.11

        • **Feedback** The new footer button opens a quick guide to signing in to GitHub.
        • **Bug reports** The app fills in the GitHub form with your entries. An optional log excerpt can be reviewed and edited before opening GitHub.
        • **Attachments** Full logs and screenshots can be added directly on GitHub after review.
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
