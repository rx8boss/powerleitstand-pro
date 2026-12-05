using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using ListBox = System.Windows.Controls.ListBox;
using TextBox = System.Windows.Controls.TextBox;

namespace PowerControlProWpf;

internal sealed record ScheduledTaskRow(string Name, string Path, string Author, string Actions,
    string Triggers, int State, bool Enabled, DateTime? LastRun, DateTime? NextRun)
{
    internal bool IsWindows => Path.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase);
    public override string ToString() => $"{Name}  ·  {Path}";
}

internal static class ScheduledTasksInventory
{
    internal static (IReadOnlyList<ScheduledTaskRow> Rows, int Unreadable) Read()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
        dynamic service = Activator.CreateInstance(type)!;
        var rows = new List<ScheduledTaskRow>();
        var unreadable = 0;
        service.Connect();
        ReadFolder((object)service.GetFolder(@"\"));
        return (rows.OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(), unreadable);

        void ReadFolder(dynamic folder)
        {
            try
            {
                foreach (dynamic task in folder.GetTasks(1))
                {
                    try
                    {
                        dynamic definition = task.Definition;
                        var actions = new List<string>();
                        foreach (dynamic action in definition.Actions)
                        {
                            if ((int)action.Type == 0) actions.Add((string)action.Path);
                            else if ((int)action.Type == 5) actions.Add($"COM · {action.ClassId}");
                            else actions.Add($"#{action.Type}");
                        }
                        var triggers = new List<string>();
                        foreach (dynamic trigger in definition.Triggers)
                            triggers.Add(Trigger((int)trigger.Type));
                        rows.Add(new((string)task.Name, (string)task.Path,
                            (string?)definition.RegistrationInfo.Author ?? "", string.Join("\n", actions),
                            string.Join(", ", triggers.Distinct()), (int)task.State, (bool)task.Enabled,
                            DateOrNull((DateTime)task.LastRunTime), DateOrNull((DateTime)task.NextRunTime)));
                    }
                    catch (Exception e) when (e is COMException or UnauthorizedAccessException) { unreadable++; }
                }
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException) { unreadable++; }
            try
            {
                foreach (dynamic child in folder.GetFolders(0)) ReadFolder((object)child);
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException) { unreadable++; }
        }
    }

    private static DateTime? DateOrNull(DateTime date) => date.Year < 1901 ? null : date;
    private static string Trigger(int type) => type switch
    {
        0 => "Event", 1 => "Time", 2 => "Daily", 3 => "Weekly", 4 or 5 => "Monthly",
        6 => "Idle", 7 => "Registration", 8 => "Boot", 9 => "Logon", 11 => "Session",
        12 => "Custom", _ => $"#{type}"
    };
}

internal sealed class ScheduledTasksWindow : Window
{
    private sealed record TaskListItem(ScheduledTaskRow Row, string State, string NextRun)
    {
        public string Name => Row.Name;
    }

    private readonly bool _english;
    private readonly ThemePalette _palette;
    private readonly TextBox _search = new() { MinHeight = 29, Margin = new(0, 3, 0, 7) };
    private TaskCategory _category;
    private readonly ListBox _list = new() { Height = 168 };
    private static readonly (string Property, int Width)[] TaskColumns =
    [
        (nameof(TaskListItem.NextRun), 128),
        (nameof(TaskListItem.State), 116),
        (nameof(TaskListItem.Name), 0)
    ];
    private static readonly Thickness CellPadding = new(8, 4, 8, 4);
    private readonly TextBlock _status, _details;
    private readonly Button _edit = new(), _delete = new(), _openScheduler = new(), _refresh = new();
    private IReadOnlyList<ScheduledTaskRow> _rows = [];
    private int _unreadable;
    private bool _loaded;
    private bool _failed;
    private bool _loading, _changing;
    private string L(string de, string en) => _english ? en : de;

    internal ScheduledTasksWindow(Window owner, ThemePalette palette, bool english)
    {
        Owner = owner;
        _english = english;
        _palette = palette;
        Title = L("Geplante Aufgaben", "Scheduled tasks");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Resources["DialogInput"] = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(palette.Colors[4]));
        Resources["DialogText"] = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(palette.Colors[5]));
        Resources["DialogBorder"] = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(palette.Colors[7]));
        foreach (var key in new[] { "InputBrush", "TextBrush", "AccentBrush", "CardBrush", "ButtonBrush", "InputBorderBrush" })
            if (owner.TryFindResource(key) is { } brush) Resources[key] = brush;
        var frame = new Border();
        Content = frame;
        _status = DialogLayout.Note(L("Aufgaben werden gelesen …", "Reading tasks …"), palette);
        _details = DialogLayout.Note(L("Wähle eine Aufgabe für Details aus.", "Select a task to see its details."), palette, 12);
        ApplyInput(_search);
        ApplyInput(_list);
        ScrollViewer.SetVerticalScrollBarVisibility(_list, ScrollBarVisibility.Hidden);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch;
        _list.ItemTemplate = CreateTaskTemplate();
        var searchCaption = DialogLayout.Note(L("Nach Aufgabe, Autor oder Programm suchen", "Search by task, author or program"), palette, 12);
        System.Windows.Automation.AutomationProperties.SetName(_search, searchCaption.Text);
        _search.TextChanged += (_, _) => RefreshRows();
        _list.SelectionChanged += (_, _) => { ShowDetails(); RefreshActions(); };
        _refresh.Content = L("Aktualisieren", "Refresh");
        _refresh.Margin = new(0, 3, 0, 7);
        _refresh.Click += async (_, _) => await LoadAsync();
        _edit.Content = L("Bearbeiten", "Edit");
        _edit.Click += async (_, _) => await ChangeTaskAsync(remove: false);
        _delete.Content = L("Löschen", "Delete");
        _delete.Click += async (_, _) => await ChangeTaskAsync(remove: true);
        _openScheduler.Content = L("Windows-Aufgabenplanung öffnen", "Open Windows Task Scheduler");
        _openScheduler.Click += (_, _) => OpenScheduler();
        var close = new Button { Content = L("Schließen", "Close"), IsCancel = true };
        close.Click += (_, _) => Close();
        var closeTop = new Button();
        closeTop.Click += (_, _) => Close();
        var bar = new Grid();
        bar.ColumnDefinitions.Add(new());
        bar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _search.Margin = new(0, 3, 8, 7);
        Grid.SetColumn(_refresh, 1);
        bar.Children.Add(_search); bar.Children.Add(_refresh);
        var access = DialogLayout.Note(CanManage
            ? L("Administratormodus · eigene Aufgaben bearbeiten oder löschen.", "Administrator mode · edit or delete your own tasks.")
            : L("Nur Ansicht · PowerLeitstand als Administrator starten, um Aufgaben zu verwalten.", "View only · start PowerLeitstand as administrator to manage tasks."), palette, 11);
        var actions = DialogLayout.Actions(_edit, _delete, close);
        var footer = DialogLayout.Stack(access, actions);
        access.Margin = new(0, 0, 0, 8);
        var detailTitle = DialogLayout.Note(L("Aufgabendetails", "Task details"), palette, 14);
        detailTitle.FontWeight = FontWeights.SemiBold;
        var body = DialogLayout.Stack(DialogLayout.UpdateCard(searchCaption, bar, CreateCategoryBar(), _status), CreateTasksTable(),
            DialogLayout.UpdateCard(detailTitle, _details), _openScheduler);
        DialogLayout.Compose(this, frame, palette, Title, english, body, footer, closeTop, preferredWidth: 720);
        UseTaskTableStyles();
        UnifiedDialogAppearance.Button(this, _delete, DialogButtonKind.Danger);
        RefreshActions();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_loading) return;
        var previous = Selection?.Path;
        _loading = true; _loaded = false; _failed = false;
        _refresh.IsEnabled = false;
        _status.Text = L("Aufgaben werden gelesen …", "Reading tasks …");
        RefreshActions();
        try { (_rows, _unreadable) = await Task.Run(ScheduledTasksInventory.Read); }
        catch (Exception e)
        {
            _failed = true;
            _status.Text = L("Aufgaben konnten nicht gelesen werden. ", "Could not read tasks. ") + UiText.Error(e, _english);
        }
        finally
        {
            _loading = false; _loaded = true;
            _refresh.IsEnabled = true;
            RefreshRows();
            if (!_failed && previous is not null)
                _list.SelectedItem = _list.Items.OfType<TaskListItem>().FirstOrDefault(item => item.Row.Path == previous);
            RefreshActions();
        }
    }

    private void RefreshRows()
    {
        if (!_loaded || _failed) return;
        var query = _search.Text.Trim();
        var matches = _rows.Where(task => _category switch
            {
                TaskCategory.Enabled => task.Enabled, TaskCategory.Disabled => !task.Enabled,
                TaskCategory.Running => task.State == 4, TaskCategory.Windows => task.IsWindows,
                TaskCategory.Other => !task.IsWindows, _ => true
            })
            .Where(task => query.Length == 0 || searchFields(task).Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        _list.ItemsSource = matches.Select(row => new TaskListItem(row, StateText(row.State), row.NextRun?.ToString("g") ?? "—")).ToArray();
        _status.Text = L($"{matches.Length} von {_rows.Count} Aufgaben", $"{matches.Length} of {_rows.Count} tasks")
            + (_unreadable == 0 ? "" : L($" · {_unreadable} Zugriffe fehlgeschlagen", $" · {_unreadable} reads failed"));
        static string searchFields(ScheduledTaskRow task) => $"{task.Name}\n{task.Path}\n{task.Author}\n{task.Actions}";
    }


    private enum TaskCategory { All, Enabled, Disabled, Running, Windows, Other }

    private FrameworkElement CreateCategoryBar()
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new(0, 0, 0, 6) };
        grid.SizeChanged += (_, e) => grid.Columns = e.NewSize.Width >= 560 ? 6 : 3;
        var template = CreateCategoryTemplate();
        Add(TaskCategory.All, L("Alle", "All"));
        Add(TaskCategory.Enabled, L("Aktiviert", "Enabled"));
        Add(TaskCategory.Disabled, L("Deaktiviert", "Disabled"));
        Add(TaskCategory.Running, L("Läuft gerade", "Running"));
        Add(TaskCategory.Windows, "Windows", L("Aufgaben im Windows-Ordner der Aufgabenplanung", "Tasks in the Windows folder of Task Scheduler"));
        Add(TaskCategory.Other, L("Weitere", "Other"), L("Aufgaben außerhalb des Windows-Ordners", "Tasks outside the Windows folder"));
        return grid;

        void Add(TaskCategory category, string label, string? tooltip = null)
        {
            var tab = new System.Windows.Controls.RadioButton
            {
                Content = label, GroupName = "ScheduledTaskCategory", ToolTip = tooltip,
                Margin = new Thickness(2), MinHeight = 32, FontSize = 12, Template = template,
                IsChecked = category == _category
            };
            System.Windows.Automation.AutomationProperties.SetName(tab, label);
            tab.Checked += (_, _) => { _category = category; RefreshRows(); };
            grid.Children.Add(tab);
        }
    }

    private System.Windows.Controls.ControlTemplate CreateCategoryTemplate()
    {
        var template = new System.Windows.Controls.ControlTemplate(typeof(System.Windows.Controls.RadioButton));
        var frame = new FrameworkElementFactory(typeof(Border), "CategoryFrame");
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        frame.SetValue(Border.PaddingProperty, new Thickness(4, 4, 4, 4));
        frame.SetResourceReference(Border.BackgroundProperty, "DialogInput");
        frame.SetResourceReference(Border.BorderBrushProperty, "DialogBorder");
        var caption = new FrameworkElementFactory(typeof(TextBlock));
        caption.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Content") { RelativeSource = RelativeSource.TemplatedParent });
        caption.SetResourceReference(TextBlock.ForegroundProperty, "DialogText");
        caption.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
        caption.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        caption.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        frame.AppendChild(caption);
        template.VisualTree = frame;
        var selected = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BackgroundProperty,
            new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(_palette.Colors[9])), "CategoryFrame"));
        selected.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "CategoryFrame"));
        template.Triggers.Add(selected);
        var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "CategoryFrame"));
        template.Triggers.Add(focus);
        return template;
    }

    private static void ApplyInput(System.Windows.Controls.Control control)
    {
        control.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "DialogInput");
        control.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "DialogText");
        control.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, "DialogBorder");
    }

    private Border CreateTasksTable()
    {
        var header = new DockPanel { Margin = new Thickness(1, 0, 1, 0) };
        foreach (var (property, width) in TaskColumns)
        {
            var title = property switch
            {
                nameof(TaskListItem.NextRun) => L("Nächster Lauf", "Next run"),
                nameof(TaskListItem.State) => "Status",
                _ => L("Aufgabe", "Task")
            };
            var label = new TextBlock
            {
                Text = title, FontSize = 11, FontWeight = FontWeights.SemiBold,
                Padding = CellPadding, TextTrimming = TextTrimming.CharacterEllipsis
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "UnifiedAccent");
            if (width > 0) label.Width = width;
            DockPanel.SetDock(label, Dock.Right);
            header.Children.Add(label);
        }

        var headerFrame = new Border
        {
            Child = header, BorderThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(7, 7, 0, 0)
        };
        headerFrame.SetResourceReference(Border.BackgroundProperty, "TaskHeaderBrush");
        headerFrame.SetResourceReference(Border.BorderBrushProperty, "DialogBorder");
        var frame = new Border
        {
            Child = DialogLayout.Stack(headerFrame, _list), CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 10)
        };
        frame.SetResourceReference(Border.BackgroundProperty, "DialogInput");
        frame.SetResourceReference(Border.BorderBrushProperty, "DialogBorder");
        return frame;
    }

    private void UseTaskTableStyles()
    {
        Resources["TaskHeaderBrush"] = BrushAt(3);
        Resources["AdapterOutline"] = BrushAt(8);
        Resources["AdapterSelectionSurface"] = BrushAt(9);
        _list.Template = (System.Windows.Controls.ControlTemplate)FindResource("AdapterListTemplate");
        var itemStyle = new Style(typeof(ListBoxItem), (Style)FindResource("AdapterListRow"));
        itemStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0)));
        itemStyle.Setters.Add(new Setter(System.Windows.Controls.Control.PaddingProperty, new Thickness(0)));
        itemStyle.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 29d));
        _list.ItemContainerStyle = itemStyle;

        SolidColorBrush BrushAt(int index) =>
            new((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(_palette.Colors[index]));
    }

    private static DataTemplate CreateTaskTemplate()
    {
        var row = new FrameworkElementFactory(typeof(DockPanel));
        foreach (var (property, width) in TaskColumns)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(property));
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetValue(TextBlock.PaddingProperty, CellPadding);
            if (width > 0) text.SetValue(FrameworkElement.WidthProperty, (double)width);
            text.SetValue(DockPanel.DockProperty, Dock.Right);
            row.AppendChild(text);
        }
        return new DataTemplate { VisualTree = row };
    }

    private bool CanManage => ElevationService.IsElevated();
    private ScheduledTaskRow? Selection => (_list.SelectedItem as TaskListItem)?.Row;

    private void RefreshActions()
    {
        var row = Selection;
        var available = !_loading && !_changing && CanManage;
        _openScheduler.IsEnabled = available;
        _edit.IsEnabled = _delete.IsEnabled = available && row is not null &&
            !row.Path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) && row.State is not (2 or 4);
    }

    private void OpenScheduler()
    {
        if (!CanManage || _loading || _changing) return;
        try
        {
            var mmc = System.IO.Path.Combine(Environment.SystemDirectory, "mmc.exe");
            var console = System.IO.Path.Combine(Environment.SystemDirectory, "taskschd.msc");
            var start = new System.Diagnostics.ProcessStartInfo(mmc) { UseShellExecute = true };
            start.ArgumentList.Add(console);
            System.Diagnostics.Process.Start(start)?.Dispose();
        }
        catch (Exception e) { ShowActionError(e); }
    }

    private async Task ChangeTaskAsync(bool remove)
    {
        if (!CanManage || _loading || _changing || Selection is not { } row) return;
        _changing = true;
        RefreshActions();
        try
        {
            var original = await Task.Run(() => ScheduledTaskChanges.Read(row));
            if (remove)
            {
                if (!ConfirmDelete(row, original.Xml)) return;
                await Task.Run(() => ScheduledTaskChanges.Delete(row, original.Xml));
            }
            else
            {
                var edited = EditTask(row, original);
                if (edited is null || edited == original) return;
                if (!ConfirmChanges(row, original, edited)) return;
                await Task.Run(() => ScheduledTaskChanges.Save(row, original, edited));
            }
            await LoadAsync();
        }
        catch (Exception e) { ShowActionError(e); }
        finally { _changing = false; RefreshActions(); }
    }

    private bool ConfirmChanges(ScheduledTaskRow row, ScheduledTaskEdit original, ScheduledTaskEdit edited)
    {
        var lines = new List<string> { row.Path };
        string Value(string s) => string.IsNullOrWhiteSpace(s) ? "—" : s;
        void Add(string label, string before, string after)
        {
            if (before != after) lines.Add($"{label}\n{Value(before)} → {Value(after)}");
        }
        string Enabled(bool value) => value ? L("Aktiviert", "Enabled") : L("Deaktiviert", "Disabled");
        Add(L("Status", "Status"), Enabled(original.Enabled), Enabled(edited.Enabled));
        Add(L("Beschreibung", "Description"), original.Description, edited.Description);
        Add(L("Startprogramm", "Program"), original.Program, edited.Program);
        Add(L("Argumente", "Arguments"), original.Arguments, edited.Arguments);
        return ThemedMessageBox.Show(this, string.Join("\n\n", lines), L("Änderungen speichern", "Save changes"),
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    private ScheduledTaskEdit? EditTask(ScheduledTaskRow row, ScheduledTaskEdit original)
    {
        var dialog = CreateActionDialog(L("Aufgabe bearbeiten", "Edit task"));
        var body = new StackPanel();
        body.Children.Add(DialogLayout.Note(row.Path, _palette, 13));
        var enabled = new System.Windows.Controls.CheckBox
        {
            Content = L("Aufgabe aktiviert", "Task enabled"), IsChecked = original.Enabled, Margin = new(0, 10, 0, 8)
        };
        enabled.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "UnifiedText");
        body.Children.Add(enabled);
        var description = AddField(L("Beschreibung", "Description"), original.Description, multiline: true);
        var program = original.HasProgram ? AddField(L("Startprogramm", "Program"), original.Program) : null;
        var arguments = original.HasProgram ? AddField(L("Argumente", "Arguments"), original.Arguments) : null;
        ScheduledTaskEdit? result = null;
        var next = new Button { Content = L("Änderungen prüfen", "Review changes") };
        next.Click += (_, _) =>
        {
            if (program is not null && string.IsNullOrWhiteSpace(program.Text))
            {
                ThemedMessageBox.Show(dialog, L("Gib ein Startprogramm an.", "Enter a program to run."),
                    L("Startprogramm", "Program"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            result = original with { Description = description.Text, Enabled = enabled.IsChecked == true,
                Program = program?.Text.Trim() ?? original.Program, Arguments = arguments?.Text ?? original.Arguments };
            dialog.DialogResult = true;
        };
        ComposeAction(dialog, body, next, CancelButton(dialog));
        dialog.ShowDialog();
        return result;

        TextBox AddField(string title, string value, bool multiline = false)
        {
            var field = new TextBox
            {
                Text = value, MinHeight = 32, MaxLength = 4096, Margin = new(0, 4, 0, 10), Padding = new(7, 4, 7, 4),
                AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap
            };
            ApplyInput(field);
            System.Windows.Automation.AutomationProperties.SetName(field, title);
            body.Children.Add(DialogLayout.Note(title, _palette, 12));
            body.Children.Add(field);
            return field;
        }
    }

    private bool ConfirmDelete(ScheduledTaskRow row, string xml)
    {
        var dialog = CreateActionDialog(L("Aufgabe löschen", "Delete task"));
        var title = DialogLayout.Note(row.Path, _palette, 14);
        var explanation = DialogLayout.Note(L("Diese geplante Aufgabe wird dauerhaft entfernt. Du kannst vorher ihre Definition als XML sichern.",
            "This scheduled task will be permanently removed. You can export its definition as XML first."), _palette, 12);
        explanation.Margin = new(0, 8, 0, 0);
        var info = DialogLayout.Note("", _palette, 11);
        var export = new Button { Content = L("XML sichern", "Export XML") };
        export.Click += (_, _) =>
        {
            if (!CanManage) return;
            var picker = new Microsoft.Win32.SaveFileDialog { Filter = "XML (*.xml)|*.xml", FileName = row.Name + ".xml", DefaultExt = ".xml" };
            if (picker.ShowDialog(dialog) != true) return;
            try
            {
                System.IO.File.WriteAllText(picker.FileName, xml, System.Text.Encoding.Unicode);
                info.Text = L("Aufgabendefinition gespeichert.", "Task definition saved.");
            }
            catch (Exception e) { info.Text = UiText.Error(e, _english); }
        };
        var delete = new Button { Content = L("Aufgabe löschen", "Delete task") };
        delete.Click += (_, _) => dialog.DialogResult = true;
        ComposeAction(dialog, DialogLayout.Stack(title, explanation, info), delete, export, CancelButton(dialog));
        UnifiedDialogAppearance.Button(dialog, delete, DialogButtonKind.Danger);
        return dialog.ShowDialog() == true;
    }

    private Window CreateActionDialog(string title)
    {
        var dialog = new Window
        {
            Owner = this, Title = title, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize
        };
        foreach (var key in new[] { "DialogInput", "DialogText", "DialogBorder" }) dialog.Resources[key] = Resources[key];
        return dialog;
    }

    private void ComposeAction(Window dialog, FrameworkElement body, params Button[] buttons)
    {
        var frame = new Border();
        dialog.Content = frame;
        var close = new Button();
        close.Click += (_, _) => dialog.Close();
        DialogLayout.Compose(dialog, frame, _palette, dialog.Title, _english, DialogLayout.UpdateCard(body),
            DialogLayout.Actions(buttons), close);
    }

    private Button CancelButton(Window dialog)
    {
        var cancel = new Button { Content = L("Abbrechen", "Cancel"), IsCancel = true };
        cancel.Click += (_, _) => dialog.Close();
        return cancel;
    }

    private void ShowActionError(Exception e) => ThemedMessageBox.Show(this, UiText.Error(e, _english),
        L("Geplante Aufgaben", "Scheduled tasks"), MessageBoxButton.OK, MessageBoxImage.Warning);

    private void ShowDetails()
    {
        if (Selection is not { } task)
        {
            _details.Text = L("Wähle eine Aufgabe für Details aus.", "Select a task to see its details.");
            return;
        }

        string Value(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
        string Formatted(DateTime? date) => date?.ToString("g") ?? "—";
        var state = StateText(task.State);
        var triggerLabels = task.Triggers.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(trigger => trigger switch
        {
            "Event" => L("Ereignis", "Event"), "Time" => L("Einmalig", "Time"),
            "Daily" => L("Täglich", "Daily"), "Weekly" => L("Wöchentlich", "Weekly"),
            "Monthly" => L("Monatlich", "Monthly"), "Idle" => L("Leerlauf", "Idle"),
            "Registration" => L("Registrierung", "Registration"), "Boot" => L("Systemstart", "Boot"),
            "Logon" => L("Anmeldung", "Logon"), "Session" => L("Sitzungswechsel", "Session"),
            "Custom" => L("Benutzerdefiniert", "Custom"), _ => trigger
        });
        _details.Text = string.Join("\n",
            task.Path,
            L("Autor: ", "Author: ") + Value(task.Author),
            L("Status: ", "Status: ") + state + " · " + (task.Enabled ? L("Aktiviert", "Enabled") : L("Deaktiviert", "Disabled")),
            L("Ziel: ", "Target: ") + Value(task.Actions),
            L("Auslöser: ", "Triggers: ") + Value(string.Join(", ", triggerLabels)),
            L("Letzter Lauf: ", "Last run: ") + Formatted(task.LastRun),
            L("Nächster Lauf: ", "Next run: ") + Formatted(task.NextRun));
    }

    private string StateText(int state) => state switch
    {
        4 => L("Wird ausgeführt", "Running"), 3 => L("Bereit", "Ready"),
        2 => L("In Warteschlange", "Queued"), 1 => L("Deaktiviert", "Disabled"),
        _ => L("Unbekannt", "Unknown")
    };
}
