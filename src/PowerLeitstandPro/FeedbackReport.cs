using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace PowerControlProWpf;

internal sealed class FeedbackDraft
{
    internal string Title = "", Message = "", Steps = "", Actual = "", Expected = "", Display = "", LogExcerpt = "";
    internal int Area = -1;
}

internal sealed class FeedbackSession
{
    internal readonly FeedbackDraft Suggestion = new();
    internal readonly FeedbackDraft Bug = new();
    internal bool IsBug;
}

internal static class FeedbackReport
{
    internal static readonly string[] Areas =
    [
        "Sofortaktionen / Immediate actions", "Timer", "Benutzerübersicht / User overview",
        "Windows-Reparatur / Windows repair", "Optionen und Design / Settings and themes",
        "Tray-Menü / Tray menu", "Protokolle / Logs", "Programme und Updates / Apps and updates",
        "Anderer Bereich / Other"
    ];
    internal const int MaximumLinkLength = 7000;
    internal const int MaximumExcerptLength = 2200;

    internal static Uri? ToGitHub(FeedbackDraft draft, bool bug, string version, string windows)
    {
        if (string.IsNullOrWhiteSpace(draft.Title)) return null;
        var fields = new Dictionary<string, string>
        {
            ["template"] = bug ? "bug_report.yml" : "feedback.yml",
            ["title"] = draft.Title,
            ["app-version"] = version
        };
        if (bug)
        {
            if (draft.Area < 0 || draft.Area >= Areas.Length || new[] { draft.Steps, draft.Actual, draft.Expected }.Any(string.IsNullOrWhiteSpace))
                return null;
            fields["windows-version"] = windows;
            fields["area"] = Areas[draft.Area];
            fields["steps"] = draft.Steps;
            fields["actual"] = draft.Actual;
            fields["expected"] = draft.Expected;
            fields["display-settings"] = draft.Display;
            if (!string.IsNullOrWhiteSpace(draft.LogExcerpt))
                fields["attachments"] = string.Join("\n", draft.LogExcerpt.ReplaceLineEndings("\n").Split('\n').Select(line => "    " + line));
        }
        else
        {
            if (string.IsNullOrWhiteSpace(draft.Message)) return null;
            fields["feedback"] = draft.Message;
        }

        var query = string.Join("&", fields.Select(field => field.Key + "=" + Uri.EscapeDataString(field.Value)));
        return new(ProjectLinks.RepositoryUrl.TrimEnd('/') + "/issues/new?" + query);
    }

    internal static string ReadErrorExcerpt(string directory)
    {
        var path = Path.Combine(directory, "errors.log");
        if (!File.Exists(path)) return "";
        // Match the event store's policy on linked storage.
        for (string? part = Path.GetFullPath(path); part is not null; part = Path.GetDirectoryName(part))
            if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked log storage is not supported.");

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var from = Math.Max(0, stream.Length - 12 * 1024);
        stream.Position = from;
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: from == 0);
        if (from != 0) reader.ReadLine();
        var rows = new Queue<string>();
        string? row;
        while ((row = reader.ReadLine()) is not null)
        {
            if (row.Length == 0) continue;
            rows.Enqueue(row);
            if (rows.Count > 8) rows.Dequeue();
        }
        var excerpt = string.Join(Environment.NewLine, rows);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (profile.Length > 0) excerpt = excerpt.Replace(profile, "[user folder]", StringComparison.OrdinalIgnoreCase);
        var username = Environment.UserName;
        if (username.Length > 2)
            excerpt = Regex.Replace(excerpt, @"(?<![\p{L}\d])" + Regex.Escape(username) + @"(?![\p{L}\d])", "[user]", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        excerpt = Regex.Replace(excerpt, @"(?i)[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}|S-1-\d+(?:-\d+){2,}", "[redacted]", RegexOptions.None, TimeSpan.FromSeconds(1));
        if (excerpt.Length <= MaximumExcerptLength) return excerpt;
        return excerpt[..(MaximumExcerptLength - 2)].TrimEnd() + " …";
    }
}
