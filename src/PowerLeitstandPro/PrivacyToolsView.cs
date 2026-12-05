using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;
using UserControl = System.Windows.Controls.UserControl;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace PowerControlProWpf;

internal sealed class PrivacyToolsView : UserControl
{
    private readonly WindowsUpdatesPage _page;
    private readonly List<Border> _cards = [];
    private readonly TextBlock _status;
    private readonly Button _ooButton, _debloatButton, _updateButton;
    private readonly TextBlock _debloatVersion;
    private bool _english, _working;
    private bool _compact;
    private ThemePalette _palette = ThemePalette.For("Standard");
    private const string Shield = "M 12,1 L 21,5 V 12 C 21,18 16,22 12,24 C 8,22 3,18 3,12 V 5 Z";
    private const string Sliders = "M 3,6 H 21 M 3,12 H 21 M 3,18 H 21 M 8,3 V 9 M 16,9 V 15 M 10,15 V 21";
    internal IReadOnlyList<Border> CardSurfaces => _cards;
    internal bool IsWorking => _working;
    internal Func<bool> HostBusy { get; set; } = () => false;
    internal Action? Back { get; set; }
    internal Action<bool>? WorkStateChanged { get; set; }
    internal Action? PresentationChanged { get; set; }
    internal Action<string>? WriteLog { get; set; }
    internal Action<AppLogError>? WriteErrorLog { get; set; }
    private string L(string de, string en) => _english ? en : de;

    internal PrivacyToolsView(WindowsUpdatesPage page)
    {
        _page = page; UseLayoutRounding = true; SnapsToDevicePixels = true;
        _status = Text("Bereit. Die Werkzeuge ändern nichts ohne deine Aktion.", 11, "SubtleTextBrush");
        _ooButton = Action("O&O öffnen", Shield);
        _debloatButton = Action("Win11Debloat öffnen", Sliders);
        _updateButton = Action("Nach Updates suchen", "M 21,12 A 9,9 0 1 1 16,4 M 16,1 V 6 H 22");
        _debloatVersion = Text("", 11, "AccentBrush");
        _ooButton.Click += (_, _) => OpenOoAsync();
        _debloatButton.Click += async (_, _) => await StartDebloatAsync();
        _updateButton.Click += async (_, _) => await CheckDebloatUpdateAsync();
        Loaded += async (_, _) => await RefreshVersionAsync();
        Build();
        SizeChanged += (_, _) =>
        {
            var compact = ActualWidth < 760;
            if (_compact != compact) { _compact = compact; Build(); PresentationChanged?.Invoke(); }
        };
    }

    internal void SetLanguage(bool english)
    {
        if (_english == english) return;
        _english = english; Build();
        if (!_working) _status.Text = L("Bereit. Die Werkzeuge ändern nichts ohne deine Aktion.", "Ready. Neither tool changes anything without your action.");
        PresentationChanged?.Invoke();
    }

    internal void SetPalette(ThemePalette palette)
    {
        _palette = palette; FontFamily = new FontFamily(palette.FontFamily);
    }

    private TextBlock Text(string text, double size, string brush = "TextBrush")
    {
        var element = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 5) };
        element.SetResourceReference(TextBlock.ForegroundProperty, brush); return element;
    }

    private Button Action(string caption, string geometry)
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(geometry), Width = 17, Height = 17, Stretch = Stretch.Uniform,
            StrokeThickness = 1.7, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
        };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextBrush");
        var label = Text(caption, 12); label.Margin = new Thickness(0);
        var content = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(icon); content.Children.Add(label);
        var button = new Button { Content = content, Height = 38, MinWidth = 188, Padding = new Thickness(10, 4, 10, 4), Style = (Style)_page.FindResource("UpdatesAction"), IsEnabled = true };
        AutomationProperties.SetName(button, caption); return button;
    }

    private void Build()
    {
        // The layout is rebuilt on width and language changes. Keep the controls
        // and their state, but detach them from the old WPF tree first.
        DialogLayout.Take(_ooButton);
        DialogLayout.Take(_debloatButton);
        DialogLayout.Take(_updateButton);
        DialogLayout.Take(_debloatVersion);
        DialogLayout.Take(_status);
        _cards.Clear();
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Border { Style = (Style)_page.FindResource("UpdatesCard"), Margin = new Thickness(0), Padding = new Thickness(10, 4, 8, 4), ClipToBounds = true };
        _cards.Add(header);
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition());
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        var bolt = ToolIcon(Shield, 23);
        headerGrid.Children.Add(bolt);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Text(L("Datenschutz & Windows-Anpassung", "Privacy & Windows setup"), 18));
        titles.Children.Add(Text(L("O&O ShutUp10++ und Win11Debloat", "O&O ShutUp10++ and Win11Debloat"), 11, "SubtleTextBrush"));
        Grid.SetColumn(titles, 1); headerGrid.Children.Add(titles);
        var back = Action(L("Zurück", "Back"), "M 15,2 L 5,12 L 15,22");
        back.MinWidth = 0; back.Width = 82; back.Height = 30; back.Padding = new Thickness(5, 2, 5, 2);
        back.Click += (_, _) => Back?.Invoke(); Grid.SetColumn(back, 2); headerGrid.Children.Add(back);
        var stripes = new System.Windows.Shapes.Path
        {
            Name = "PrivacyHeaderStripes",
            Data = Geometry.Parse("M 65,0 L 67,0 L 8,54 L 6,54 Z M 90,0 L 92,0 L 33,54 L 31,54 Z M 94,0 L 110,0 L 51,54 L 35,54 Z"),
            Width = 70, Height = 40, Stretch = Stretch.Fill, Opacity = .23, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        stripes.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AccentBrush");
        Grid.SetColumn(stripes, 3); headerGrid.Children.Add(stripes);
        header.Child = headerGrid; root.Children.Add(header);

        var cardsHost = new Grid();
        var compact = _compact;
        cardsHost.ColumnDefinitions.Add(new ColumnDefinition());
        if (!compact) { cardsHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) }); cardsHost.ColumnDefinitions.Add(new ColumnDefinition()); }
        var ooCard = Card(Shield,
            "O&O ShutUp10++",
            L("Datenschutzoptionen für Windows 10 und 11 prüfen und gezielt ändern.",
              "Review and adjust privacy settings for Windows 10 and 11."),
            Text(L("Erster Bezug online · danach lokal verfügbar", "First download online · then available locally"), 11, "AccentBrush"), _ooButton);
        var debloatCard = Card(Sliders,
            "Win11Debloat",
            L("Vorinstallierte Apps und Windows-Einstellungen prüfen. Änderungen wählst du im Werkzeug aus.",
              "Review preinstalled apps and Windows settings. Choose changes in the tool."),
            _debloatVersion, _debloatButton, _updateButton);
        if (compact)
        {
            ooCard.Margin = new Thickness(0, 0, 0, 8); debloatCard.Margin = new Thickness(0);
            Grid.SetRow(ooCard, 0); Grid.SetRow(debloatCard, 1);
            cardsHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); cardsHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else { Grid.SetColumn(ooCard, 0); Grid.SetColumn(debloatCard, 2); }
        cardsHost.Children.Add(ooCard); cardsHost.Children.Add(debloatCard);
        var scroll = new ScrollViewer
        {
            Content = cardsHost, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, CanContentScroll = false
        };
        Grid.SetRow(scroll, 2); root.Children.Add(scroll);
        _status.Margin = new Thickness(0);
        var statusCard = new Border
        {
            Style = (Style)_page.FindResource("UpdatesCard"), Child = _status,
            Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(10, 7, 10, 7)
        };
        Grid.SetRow(statusCard, 3); root.Children.Add(statusCard); _cards.Add(statusCard);
        var outer = new Border
        {
            Style = (Style)_page.FindResource("UpdatesCard"), Child = root,
            Margin = new Thickness(5, 3, 5, 3), Padding = new Thickness(10)
        };
        Content = outer; _cards.Add(outer);
        SetCaption(_ooButton, L("O&O öffnen", "Open O&O"));
        SetCaption(_debloatButton, L("Win11Debloat öffnen", "Open Win11Debloat"));
        SetCaption(_updateButton, L("Nach Updates suchen", "Check for updates"));
        SetVersion(_version);
    }

    private static void SetCaption(Button button, string caption)
    {
        if (button.Content is StackPanel panel && panel.Children[1] is TextBlock label) label.Text = caption;
        AutomationProperties.SetName(button, caption);
    }

    private static System.Windows.Shapes.Path ToolIcon(string data, double size)
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(data), Width = size, Height = size, Stretch = Stretch.Uniform,
            StrokeThickness = 1.7, VerticalAlignment = VerticalAlignment.Center
        };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AccentBrush");
        return icon;
    }

    private Border Card(string glyph, string title, string description, TextBlock note, params Button[] actions)
    {
        var card = new Border { Style = (Style)_page.FindResource("UpdatesCard"), Padding = new Thickness(14), Margin = new Thickness(0), MinHeight = 158 };
        var body = new DockPanel();
        var footer = new StackPanel();
        note.Margin = new Thickness(0, 0, 0, 8); footer.Children.Add(note);
        foreach (var action in actions)
        {
            action.HorizontalAlignment = HorizontalAlignment.Stretch;
            action.Margin = new Thickness(0, 0, 0, 5);
            footer.Children.Add(action);
        }
        DockPanel.SetDock(footer, Dock.Bottom); body.Children.Add(footer);
        var content = new StackPanel();
        var headingRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var icon = ToolIcon(glyph, 23); icon.Margin = new Thickness(0, 0, 10, 0);
        headingRow.Children.Add(icon);
        var heading = Text(title, 18, "AccentBrush"); heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(0); headingRow.Children.Add(heading); content.Children.Add(headingRow);
        var summary = Text(description, 12, "SubtleTextBrush");
        summary.Margin = new Thickness(0);
        var descriptionFrame = new Border
        {
            Child = summary, Padding = new Thickness(9, 7, 9, 7),
            Margin = new Thickness(0, 0, 0, 10), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1)
        };
        descriptionFrame.SetResourceReference(Border.BackgroundProperty, "InputBrush");
        descriptionFrame.SetResourceReference(Border.BorderBrushProperty, "InputBorderBrush");
        content.Children.Add(descriptionFrame);
        body.Children.Add(content); card.Child = body; _cards.Add(card); return card;
    }

    private void OpenOoAsync()
    {
        if (_working || HostBusy()) return;
        try
        {
            var owner = Window.GetWindow(this) ?? throw new InvalidOperationException("App-Fenster nicht verfügbar.");
            new PrivacyDownloadWindow(owner, _page, _palette, _english).ShowDialog();
        }
        catch (Exception e) { Report(e, L("O&O starten", "Start O&O")); _status.Text = UiText.Error(e, _english); }
    }

    private async Task StartDebloatAsync()
    {
        if (_working || HostBusy() || _page.IsWorking) return;
        var owner = Window.GetWindow(this);
        if (owner is null || !ConfirmDebloatStart(owner)) return;
        _working = true; _page.PrivacyWorking = true; SetAvailability(); WorkStateChanged?.Invoke(true); _page.RefreshAvailability();
        _status.Text = L("Offline-Paket und Prüfsumme werden geprüft …", "Checking offline package and checksum …");
        Win11DebloatPackage.Launch? launch = null;
        Process? process = null;
        var exited = false;
        try
        {
            launch = await Task.Run(() => Win11DebloatPackage.PrepareLaunch(CancellationToken.None));
            SetVersion(launch.Version);
            var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
            if (!File.Exists(powershell)) throw new FileNotFoundException(L("Windows PowerShell 5.1 wurde nicht gefunden.", "Windows PowerShell 5.1 was not found."), powershell);
            var start = new ProcessStartInfo(powershell)
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = launch.Directory
            };
            foreach (var argument in new[] { "-NoProfile", "-STA", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                         "-WindowStyle", "Hidden", "-File", launch.Script, "-Silent" })
                start.ArgumentList.Add(argument);
            _status.Text = L("Win11Debloat startet … Bitte bestätige gegebenenfalls die Windows-Abfrage.", "Starting Win11Debloat … Confirm the Windows prompt if shown.");
            process = await Task.Run(() => Process.Start(start))
                ?? throw new IOException(L("Win11Debloat konnte nicht gestartet werden.", "Could not start Win11Debloat."));
            _status.Text = L("Win11Debloat läuft in einem eigenen Fenster.", "Win11Debloat runs in its own window.");
            await process.WaitForExitAsync();
            exited = true;
            if (process.ExitCode != 0)
                throw new IOException(L($"Win11Debloat wurde mit Fehlercode {process.ExitCode} beendet.", $"Win11Debloat exited with code {process.ExitCode}."));
            _status.Text = L("Win11Debloat wurde geschlossen.", "Win11Debloat closed.");
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            _status.Text = L("Start durch dich abgebrochen; es wurden keine Änderungen vorgenommen.", "You cancelled the launch; no changes were made.");
        }
        catch (Exception e)
        {
            _status.Text = UiText.Error(e, _english); Report(e, L("Win11Debloat starten", "Start Win11Debloat"));
            ThemedMessageBox.Show(owner, _status.Text, "Win11Debloat", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            if (launch is not null && (process is null || exited)) Win11DebloatPackage.Cleanup(launch);
            process?.Dispose();
            _working = false; _page.PrivacyWorking = false; SetAvailability(); WorkStateChanged?.Invoke(false); _page.RefreshAvailability(); PresentationChanged?.Invoke();
        }
    }

    internal void RefreshAvailability() => SetAvailability();

    private bool ConfirmDebloatStart(Window owner)
    {
        var dialog = new Window
        {
            Owner = owner, Title = "Win11Debloat", ShowInTaskbar = false, WindowStyle = WindowStyle.None,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize
        };
        dialog.Resources["DialogInput"] = _page.FindResource("InputBrush");
        dialog.Resources["DialogBorder"] = _page.FindResource("InputBorderBrush");
        var frame = new Border();
        dialog.Content = frame;
        var title = DialogLayout.Note(L($"Offline verfügbar · {_version}", $"Available offline · {_version}"), _palette, 15);
        title.FontWeight = FontWeights.SemiBold;
        var description = DialogLayout.Note(L("Win11Debloat öffnet sein eigenes Fenster. Dort kannst du Änderungen an Windows auswählen und bestätigen.",
            "Win11Debloat opens its own window. You can choose and confirm Windows changes there."), _palette);
        description.Margin = new(0, 8, 0, 0);
        var admin = DialogLayout.Note(L("Windows kann beim Start nach Administratorrechten fragen.",
            "Windows may ask for administrator approval during launch."), _palette, 12);
        var start = Action(L("Win11Debloat öffnen", "Open Win11Debloat"), Sliders);
        start.MinWidth = 0;
        var cancel = new Button { Content = L("Abbrechen", "Cancel"), IsCancel = true };
        var close = new Button();
        start.Click += (_, _) => dialog.DialogResult = true;
        cancel.Click += (_, _) => dialog.Close();
        close.Click += (_, _) => dialog.Close();
        DialogLayout.Compose(dialog, frame, _palette, dialog.Title, _english,
            DialogLayout.Stack(DialogLayout.UpdateCard(title, description), admin),
            DialogLayout.Actions(start, cancel), close);
        foreach (var label in UnifiedDialogAppearance.Children<TextBlock>(start.Content))
            label.SetResourceReference(TextBlock.ForegroundProperty, "UnifiedText");
        foreach (var icon in UnifiedDialogAppearance.Children<System.Windows.Shapes.Path>(start.Content))
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "UnifiedText");
        return dialog.ShowDialog() == true;
    }

    private void SetAvailability()
    {
        _ooButton.IsEnabled = _debloatButton.IsEnabled = _updateButton.IsEnabled = !_working && !HostBusy() && !_page.IsWorking;
    }

    private string _version = Win11DebloatPackage.Version;

    private void SetVersion(string version)
    {
        _version = version;
        _debloatVersion.Text = L($"Lokal verfügbar: {version}", $"Available locally: {version}");
    }

    private async Task RefreshVersionAsync() => SetVersion(await Task.Run(Win11DebloatPackage.LocalVersion));

    private async Task CheckDebloatUpdateAsync()
    {
        if (_working || HostBusy() || _page.IsWorking) return;
        _working = true; SetAvailability();
        _status.Text = L("Stabile Win11Debloat-Version auf GitHub prüfen …", "Checking the stable Win11Debloat release on GitHub …");
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            var update = await Win11DebloatPackage.FindUpdateAsync(limit.Token);
            await RefreshVersionAsync();
            if (update is null)
            {
                _status.Text = L("Win11Debloat ist aktuell.", "Win11Debloat is up to date.");
                return;
            }
            if (ThemedMessageBox.Show(Window.GetWindow(this),
                    L($"Win11Debloat {update.Version} als neue lokale Fassung herunterladen?", $"Download Win11Debloat {update.Version} for local use?"),
                    "Win11Debloat", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                _status.Text = L($"Version {update.Version} ist verfügbar.", $"Version {update.Version} is available.");
                return;
            }
            _status.Text = L("Paket wird heruntergeladen und geprüft …", "Downloading and verifying the package …");
            await Win11DebloatPackage.SaveUpdateAsync(update, limit.Token);
            await RefreshVersionAsync();
            _status.Text = L($"Version {update.Version} ist jetzt offline verfügbar.", $"Version {update.Version} is now available offline.");
            WriteLog?.Invoke($"Win11Debloat · {update.Version}");
        }
        catch (Exception e)
        {
            _status.Text = OnlineConnection.Message(e, _english) + " " + L("Die lokale Fassung bleibt verfügbar.", "The local version remains available.");
            Report(e, L("Updates prüfen", "Check for updates"));
        }
        finally { _working = false; SetAvailability(); }
    }

    private void Report(Exception error, string operation)
    {
        if (error is System.ComponentModel.Win32Exception { NativeErrorCode: 1223 }) return;
        if (WriteErrorLog is not null) WriteErrorLog(new("Datenschutzwerkzeuge", operation, UiText.Error(error, _english), "0x" + error.HResult.ToString("X8")));
        else WriteLog?.Invoke("Datenschutzwerkzeuge · " + operation + ": " + UiText.Error(error, _english));
    }
}
