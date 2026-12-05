using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;
using Brush = System.Windows.Media.Brush;

namespace PowerControlProWpf;

internal sealed class FeedbackWindow : Window
{
    private readonly ThemePalette _palette;
    private readonly bool _english;
    private readonly Action<Uri> _open;
    private readonly FeedbackSession _session;
    private readonly string _version, _windows, _logDirectory;
    private string L(string de, string en) => _english ? en : de;

    private FeedbackWindow(Window owner, ThemePalette palette, bool english, Action<Uri> open,
        FeedbackSession session, string version, string windows, string logDirectory)
    {
        Owner = owner;
        _palette = palette;
        _english = english;
        _open = open;
        _session = session;
        _version = version;
        _windows = windows;
        _logDirectory = logDirectory;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = System.Windows.Media.Brushes.Transparent;
        AllowsTransparency = true;

        foreach (var (key, index) in new[] { ("DialogInput", 4), ("DialogBorder", 8), ("DialogButtonBackground", 9),
                     ("InputBrush", 4), ("TextBrush", 5), ("AccentBrush", 7), ("CardBrush", 3), ("InputBorderBrush", 8) })
            Resources[key] = BrushAt(index);
    }

    private Brush BrushAt(int index) =>
        new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(_palette.Colors[index]));

    internal static void Open(Window owner, ThemePalette palette, bool english, Action<Uri> open,
        FeedbackSession session, string version, string windows, string logDirectory)
    {
        FeedbackWindow Create(Window parent) => new(parent, palette, english, open, session, version, windows, logDirectory);
        var introduction = Create(owner);
        if (!introduction.ShowIntroduction()) return;
        Create(owner).ShowForm();
    }

    private bool ShowIntroduction()
    {
        var signIn = new Button { Content = L("↗ Bei GitHub anmelden", "↗ Sign in to GitHub") };
        var next = new Button { Content = L("Weiter zum Formular →", "Continue to form →"), IsDefault = true };
        signIn.Click += (_, _) => OpenBrowser(new Uri("https://github.com/login"));
        next.Click += (_, _) => DialogResult = true;
        var body = DialogLayout.Stack(LoginNotice(),
            Step(1, L("Bei GitHub anmelden", "Sign in to GitHub"),
                L("Wenn du schon angemeldet bist, kannst du direkt weiter.", "If you are already signed in, you can continue.")),
            Step(2, L("Meldung in PowerLeitstand ausfüllen", "Write your report in PowerLeitstand"),
                L("Wähle Feedback oder Fehler melden. Einen Protokollauszug kannst du vorher prüfen.", "Choose feedback or report a bug. You can review a log excerpt first.")),
            Step(3, L("Auf GitHub prüfen und absenden", "Review and submit on GitHub"),
                L("Die Felder werden übernommen. Logdateien und Screenshots hängst du selbst an.", "Your fields are transferred. Attach any log files and screenshots yourself.")));
        Compose(L("Feedback & Fehler melden", "Feedback & bug reports"), body,
            DialogLayout.Actions(signIn, next), 600);
        return ShowDialog() == true;
    }

    private Border Step(int number, string title, string description)
    {
        var numberText = DialogLayout.Note(number.ToString(), _palette, 15);
        numberText.FontWeight = FontWeights.Bold;
        numberText.TextAlignment = TextAlignment.Center;
        var badge = new Border
        {
            Child = numberText, Width = 32, Padding = new(0, 5, 0, 5), CornerRadius = new(6),
            Background = BrushAt(9), BorderBrush = BrushAt(7), BorderThickness = new(1), Margin = new(0, 0, 10, 0)
        };
        var heading = DialogLayout.Note(title, _palette, 15);
        heading.FontWeight = FontWeights.SemiBold;
        var note = DialogLayout.Note(description, _palette, 12);
        note.Margin = new(0, 3, 0, 0);
        var row = new DockPanel();
        row.Children.Add(badge);
        row.Children.Add(DialogLayout.Stack(heading, note));
        return DialogLayout.UpdateCard(row);
    }

    private void ShowForm()
    {
        var suggestionPanel = SuggestionBody();
        var bugPanel = BugBody();
        var hint = DialogLayout.Note("", _palette, 11);
        var feedback = new Button { Content = L("Feedback geben", "Give feedback") };
        var bug = new Button { Content = L("Fehler melden", "Report a bug") };
        // Keep both forms alive so switching tabs preserves what has been typed.
        var tabs = DialogLayout.Actions(feedback, bug);
        var panels = new Grid();
        panels.Children.Add(suggestionPanel);
        panels.Children.Add(bugPanel);
        void Select(bool selectBug)
        {
            _session.IsBug = selectBug;
            bugPanel.Visibility = selectBug ? Visibility.Visible : Visibility.Collapsed;
            suggestionPanel.Visibility = selectBug ? Visibility.Collapsed : Visibility.Visible;
            feedback.Background = BrushAt(selectBug ? 4 : 9);
            bug.Background = BrushAt(selectBug ? 9 : 4);
            System.Windows.Automation.AutomationProperties.SetItemStatus(feedback, selectBug ? "" : L("Ausgewählt", "Selected"));
            System.Windows.Automation.AutomationProperties.SetItemStatus(bug, selectBug ? L("Ausgewählt", "Selected") : "");
            hint.Text = "";
        }
        feedback.Click += (_, _) => Select(false);
        bug.Click += (_, _) => Select(true);
        var close = new Button { Content = L("Schließen", "Close"), IsCancel = true };
        close.Click += (_, _) => Close();
        var project = new Button { Content = L("↗ Auf GitHub prüfen", "↗ Review on GitHub") };
        project.Click += (_, _) =>
        {
            var draft = _session.IsBug ? _session.Bug : _session.Suggestion;
            var url = FeedbackReport.ToGitHub(draft, _session.IsBug, _version, _windows);
            if (url is null)
            {
                hint.Text = L("Bitte fülle zuerst die mit * markierten Felder aus.", "Complete the fields marked * first.");
                return;
            }
            if (url.AbsoluteUri.Length > FeedbackReport.MaximumLinkLength)
            {
                hint.Text = L("Die Meldung ist für den GitHub-Link zu lang. Kürze den Text oder füge größere Auszüge im Browser als Datei an.",
                    "The report is too long for the GitHub link. Shorten it or attach larger excerpts as a file in the browser.");
                return;
            }
            if (OpenBrowser(url)) hint.Text = L("Im Browser kannst du die Meldung prüfen und absenden. Deine Eingaben bleiben hier erhalten.",
                "Review and submit your report in the browser. Your draft stays here.");
        };
        var footer = DialogLayout.Stack(hint, LoginNotice(), DialogLayout.Actions(close, project));
        hint.Margin = new(0, 0, 0, 5);
        Compose(L("Feedback & Fehler melden", "Feedback & bug reports"),
            DialogLayout.Stack(tabs, panels), footer, 665);
        UnifiedDialogAppearance.Button(this, close, DialogButtonKind.Danger);
        tabs.Margin = new(0, 0, 0, 10);
        Select(_session.IsBug);
        ShowDialog();
    }

    private FrameworkElement SuggestionBody()
    {
        var draft = _session.Suggestion;
        return DialogLayout.Stack(
            Section(L("Deine Rückmeldung", "Your feedback")),
            Field(L("Titel *", "Title *"), draft.Title, value => draft.Title = value, 120),
            Field(L("Vorschlag oder Rückmeldung *", "Suggestion or feedback *"), draft.Message, value => draft.Message = value, 3500, 125),
            Section(L("Kontext", "Context")),
            Field(L("App-Version", "App version"), _version, null, 100));
    }

    private FrameworkElement BugBody()
    {
        var draft = _session.Bug;
        var filters = new ComboBox
        {
            ItemsSource = FeedbackReport.Areas.Select(area => area.Contains(" / ")
                ? area.Split(" / ")[_english ? 1 : 0] : area).ToArray(),
            SelectedIndex = draft.Area, MinHeight = 32, Margin = new(0, 4, 0, 8)
        };
        if (Owner.TryFindResource(typeof(ComboBox)) is Style comboStyle) filters.Style = comboStyle;
        if (Owner.TryFindResource(typeof(ComboBoxItem)) is Style itemStyle) filters.ItemContainerStyle = itemStyle;
        ScrollViewer.SetVerticalScrollBarVisibility(filters, ScrollBarVisibility.Hidden);
        var areaLabel = L("Betroffener Bereich *", "Affected area *");
        System.Windows.Automation.AutomationProperties.SetName(filters, areaLabel);
        filters.SelectionChanged += (_, _) => draft.Area = filters.SelectedIndex;
        var logNotice = DialogLayout.Note("", _palette, 12);
        void UpdateLogLabel() => logNotice.Text = draft.LogExcerpt.Length > 0
            ? L("Geprüfter Auszug wird übernommen. Dateien und Screenshots bitte im Browser anhängen.",
                "Reviewed excerpt will be included. Attach files and screenshots in the browser.")
            : L("Vollständige Logdateien und Screenshots im Browser selbst anhängen.", "Attach full log files and screenshots in the browser yourself.");
        UpdateLogLabel();
        var preview = new Button { Content = L("Protokoll prüfen", "Review log"), Margin = new(0, 7, 0, 0), MinHeight = 30 };
        preview.Click += (_, _) =>
        {
            try { ReviewLog(draft); UpdateLogLabel(); }
            catch (Exception e)
            {
                ThemedMessageBox.Show(this, L("Das Protokoll konnte nicht gelesen werden. ", "The log could not be read. ")
                    + UiText.Error(e, _english), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        return DialogLayout.Stack(Section(L("Bereich und System", "Area and system")),
            Field(L("Titel *", "Title *"), draft.Title, value => draft.Title = value, 120),
            Columns(Field(L("App-Version *", "App version *"), _version, null, 100),
                Field(L("Windows-Version *", "Windows version *"), _windows, null, 100),
                DialogLayout.Stack(Label(areaLabel), filters)),
            Section(L("Fehler beschreiben", "Describe the issue")),
            Field(L("Schritte zum Nachstellen *", "Steps to reproduce *"), draft.Steps, value => draft.Steps = value, 1800, 57),
            Columns(Field(L("Was ist passiert? *", "Actual behavior *"), draft.Actual, value => draft.Actual = value, 1200, 55),
                Field(L("Was sollte passieren? *", "Expected behavior *"), draft.Expected, value => draft.Expected = value, 1200, 55)),
            Field(L("Design, App-Größe und Sprache", "Theme, app size and language"), draft.Display, value => draft.Display = value, 180),
            DialogLayout.UpdateCard(Label(L("Screenshots und Protokollauszug · optional", "Screenshots and log excerpt · optional")), logNotice, preview));
    }

    private void ReviewLog(FeedbackDraft draft)
    {
        var review = new FeedbackWindow(this, _palette, _english, _open, _session, _version, _windows, _logDirectory);
        var excerpt = draft.LogExcerpt.Length > 0 ? draft.LogExcerpt : FeedbackReport.ReadErrorExcerpt(_logDirectory);
        var edit = review.Input(excerpt, FeedbackReport.MaximumExcerptLength, 150, false);
        var heading = L("Protokollauszug prüfen", "Review log excerpt");
        System.Windows.Automation.AutomationProperties.SetName(edit, heading);
        var description = DialogLayout.Note(L("Prüfe den Text auf persönliche Daten. Du kannst Zeilen entfernen oder den Auszug übernehmen.",
            "Check the text for personal information. Remove any lines you do not want to share."), _palette);
        var status = DialogLayout.Note(excerpt.Length == 0 ? L("Kein Fehlerprotokoll gefunden.", "No error log found.") : "", _palette, 11);
        var omit = new Button { Content = L("Ohne Auszug", "Omit excerpt") };
        omit.Click += (_, _) => { draft.LogExcerpt = ""; review.Close(); };
        var use = new Button { Content = L("Auszug übernehmen", "Include excerpt"), IsEnabled = !string.IsNullOrWhiteSpace(edit.Text) };
        use.Click += (_, _) => { draft.LogExcerpt = edit.Text; review.Close(); };
        var save = new Button { Content = L("Als Datei speichern", "Save as file"), IsEnabled = use.IsEnabled };
        save.Click += (_, _) =>
        {
            var picker = new Microsoft.Win32.SaveFileDialog
            {
                FileName = "PowerLeitstand-Fehlerauszug.txt", Filter = "Text (*.txt)|*.txt", DefaultExt = ".txt"
            };
            if (picker.ShowDialog(review) != true) return;
            try
            {
                File.WriteAllText(picker.FileName, edit.Text, Encoding.UTF8);
                status.Text = L("Datei gespeichert. Du kannst sie im Browser anhängen.", "File saved. You can attach it in the browser.");
            }
            catch (Exception e) { status.Text = UiText.Error(e, _english); }
        };
        edit.TextChanged += (_, _) => use.IsEnabled = save.IsEnabled = !string.IsNullOrWhiteSpace(edit.Text);
        review.Compose(heading, DialogLayout.Stack(description, edit, status), DialogLayout.Actions(omit, save, use), 615);
        review.ShowDialog();
    }

    private FrameworkElement Field(string label, string value, Action<string>? change, int maxLength, int height = 0)
    {
        var input = Input(value, maxLength, height, change is null);
        System.Windows.Automation.AutomationProperties.SetName(input, label);
        if (change is not null) input.TextChanged += (_, _) => change(input.Text);
        return DialogLayout.Stack(Label(label), input);
    }

    private TextBox Input(string value, int maxLength, int height, bool readOnly)
    {
        var input = new TextBox
        {
            Text = value, MaxLength = maxLength, IsReadOnly = readOnly, MinHeight = 32,
            Padding = new(8, 5, 8, 5), Margin = new(0, 4, 0, 8),
            BorderThickness = new(1), VerticalContentAlignment = VerticalAlignment.Center
        };
        if (height > 0)
        {
            input.Height = height;
            input.AcceptsReturn = true;
            input.TextWrapping = TextWrapping.Wrap;
            input.VerticalContentAlignment = VerticalAlignment.Top;
            input.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        }
        input.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "DialogInput");
        input.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "UnifiedText");
        input.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, "DialogBorder");
        return input;
    }

    private TextBlock Label(string value)
    {
        var text = DialogLayout.Note(value, _palette, 12);
        text.FontWeight = FontWeights.SemiBold;
        return text;
    }

    private TextBlock Section(string title)
    {
        var text = Label(title);
        text.Foreground = BrushAt(7);
        text.Margin = new(0, 3, 0, 7);
        return text;
    }

    private static Grid Columns(params FrameworkElement[] elements)
    {
        var row = new Grid();
        for (var index = 0; index < elements.Length; index++)
        {
            if (index > 0) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new(8) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(elements[index], index * 2);
            row.Children.Add(elements[index]);
        }
        return row;
    }

    private Border LoginNotice()
    {
        var title = Label(L("GitHub-Anmeldung erforderlich", "GitHub sign-in required"));
        title.Foreground = System.Windows.Media.Brushes.Moccasin;
        var body = DialogLayout.Note(L("Melde dich bei Bedarf im Browser an. Deine Meldung wird erst durch Absenden auf GitHub veröffentlicht.",
            "Sign in in your browser if needed. Your report becomes public when you submit it on GitHub."), _palette, 11);
        body.Foreground = System.Windows.Media.Brushes.White;
        body.Margin = new(0, 3, 0, 0);
        var card = DialogLayout.UpdateCard(title, body);
        card.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 39, 23));
        card.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(212, 154, 71));
        return card;
    }

    private bool OpenBrowser(Uri url)
    {
        try { _open(url); return true; }
        catch (Exception e)
        {
            ThemedMessageBox.Show(this, L("GitHub konnte nicht geöffnet werden. ", "GitHub could not be opened. ")
                + UiText.Error(e, _english), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private void Compose(string title, FrameworkElement body, FrameworkElement footer, double width)
    {
        Title = title;
        var frame = new Border();
        Content = frame;
        var close = new Button();
        close.Click += (_, _) => Close();
        DialogLayout.Compose(this, frame, _palette, title, _english, body, footer, close, preferredWidth: width,
            fitHeightToOwner: false);
    }
}
