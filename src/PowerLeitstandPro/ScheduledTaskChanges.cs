using System.Security.Principal;
using System.Xml.Linq;

namespace PowerControlProWpf;

internal sealed record ScheduledTaskEdit(string Xml, string Description, bool Enabled, string Program, string Arguments, bool HasProgram);

internal static class ScheduledTaskChanges
{
    internal static ScheduledTaskEdit Read(ScheduledTaskRow row)
    {
        dynamic task = GetEditableTask(row, out _);
        dynamic definition = task.Definition;
        dynamic? action = SingleProgram((object)definition);
        return new((string)task.Xml, (string?)definition.RegistrationInfo.Description ?? "", (bool)task.Enabled,
            action is null ? "" : (string?)action.Path ?? "", action is null ? "" : (string?)action.Arguments ?? "", action is not null);
    }

    internal static void Save(ScheduledTaskRow row, ScheduledTaskEdit original, ScheduledTaskEdit edited)
    {
        dynamic task = GetEditableTask(row, out object folderObject);
        EnsureUnchanged((object)task, original.Xml);
        dynamic definition = task.Definition;
        definition.RegistrationInfo.Description = edited.Description;
        definition.Settings.Enabled = edited.Enabled;
        if (original.HasProgram)
        {
            dynamic action = SingleProgram((object)definition) ?? throw new InvalidOperationException("Die Startaktion hat sich geändert.");
            if (string.IsNullOrWhiteSpace(edited.Program)) throw new ArgumentException("Ein Startprogramm ist erforderlich.");
            action.Path = edited.Program.Trim();
            action.Arguments = edited.Arguments;
        }
        // Update the existing task, retain its principal ACL, and suppress registration triggers.
        const int flags = 0x4 | 0x10 | 0x20;
        dynamic folder = folderObject;
        using var identity = WindowsIdentity.GetCurrent();
        folder.RegisterTaskDefinition(row.Name, definition, flags, identity.User!.Value, null, 3, null);
    }

    internal static void Delete(ScheduledTaskRow row, string expectedXml)
    {
        dynamic task = GetEditableTask(row, out object folderObject);
        EnsureUnchanged((object)task, expectedXml);
        dynamic folder = folderObject;
        folder.DeleteTask(row.Name, 0);
    }

    private static object GetEditableTask(ScheduledTaskRow row, out object folderObject)
    {
        if (!ElevationService.IsElevated()) throw new UnauthorizedAccessException("PowerLeitstand benötigt Administratorrechte.");
        if (row.Path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Microsoft-Aufgaben werden in der Windows-Aufgabenplanung verwaltet.");
        var separator = row.Path.LastIndexOf('\\');
        if (separator < 0 || !string.Equals(row.Path[(separator + 1)..], row.Name, StringComparison.Ordinal))
            throw new InvalidOperationException("Der Aufgabenpfad ist ungültig.");
        var type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        dynamic folder = service.GetFolder(separator == 0 ? @"\" : row.Path[..separator]);
        dynamic task = folder.GetTask(row.Name);
        if (!string.Equals((string)task.Path, row.Path, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Die Aufgabe konnte nicht eindeutig zugeordnet werden.");
        if ((int)task.State is 2 or 4) throw new InvalidOperationException("Die Aufgabe läuft oder wartet auf die Ausführung.");
        dynamic principal = task.Definition.Principal;
        var user = (string?)principal.UserId;
        if ((int)principal.LogonType != 3 || !IsCurrentUser(user, (string)task.Xml))
            throw new UnauthorizedAccessException("Aufgaben mit einem anderen Anmeldekonto werden in Windows verwaltet.");
        folderObject = folder;
        return task;
    }

    private static bool IsCurrentUser(string? user, string taskXml)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is null) return false;
        // The COM principal may return an unqualified alias. The registered XML
        // retains the actual SID, which identifies the account without guessing.
        XNamespace scheduler = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var principals = XDocument.Parse(taskXml).Root?.Element(scheduler + "Principals")?
            .Elements(scheduler + "Principal").ToArray();
        if (principals is { Length: 1 } && principals[0].Element(scheduler + "UserId")?.Value is { } registeredUser
            && registeredUser.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase))
            return string.Equals(registeredUser, identity.User.Value, StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(user)) return false;
        if (string.Equals(user, identity.User?.Value, StringComparison.OrdinalIgnoreCase)
            || string.Equals(user, identity.Name, StringComparison.OrdinalIgnoreCase)) return true;
        try { return new NTAccount(user).Translate(typeof(SecurityIdentifier)).Equals(identity.User); }
        catch (IdentityNotMappedException) { return false; }
    }

    private static object? SingleProgram(dynamic definition)
    {
        dynamic actions = definition.Actions;
        if ((int)actions.Count != 1) return null;
        dynamic action = actions.Item(1);
        return (int)action.Type == 0 ? action : null;
    }

    private static void EnsureUnchanged(dynamic task, string xml)
    {
        if (!string.Equals((string)task.Xml, xml, StringComparison.Ordinal))
            throw new InvalidOperationException("Die Aufgabe wurde inzwischen geändert. Bitte aktualisieren.");
    }
}
