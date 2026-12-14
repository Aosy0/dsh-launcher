using System.IO;
using System.Threading;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace DshLauncher.Ui;

internal static class Theme
{
    public static readonly SolidColorBrush Page = Brush(0x14, 0x14, 0x15);
    public static readonly SolidColorBrush Deep = Brush(0x0f, 0x0f, 0x10);
    public static readonly SolidColorBrush Card = Brush(0x19, 0x19, 0x1b);
    public static readonly SolidColorBrush Raised = Brush(0x23, 0x23, 0x25);
    public static readonly SolidColorBrush Text = Brush(0xed, 0xed, 0xed);
    public static readonly SolidColorBrush Secondary = Brush(0xa1, 0xa1, 0xa6);
    public static readonly SolidColorBrush Muted = Brush(0x85, 0x85, 0x8b);
    public static readonly SolidColorBrush Line = Brush(0xed, 0xed, 0xed, 0x14);
    public static readonly SolidColorBrush Line2 = Brush(0xed, 0xed, 0xed, 0x24);
    public static readonly SolidColorBrush Positive = Brush(0x4c, 0xc3, 0x8a);
    public static readonly SolidColorBrush Attention = Brush(0xd9, 0xa4, 0x41);
    public static readonly SolidColorBrush AttentionSoft = Brush(0xd9, 0xa4, 0x41, 0x22);
    public static readonly SolidColorBrush AttentionLine = Brush(0xd9, 0xa4, 0x41, 0x55);
    public static readonly SolidColorBrush Off = Brush(0x5a, 0x5a, 0x60);
    public static readonly SolidColorBrush Danger = Brush(0xc9, 0xa8, 0xa8);
    public static readonly SolidColorBrush Ink = Brush(0x14, 0x14, 0x15);

    public static readonly FontFamily Sans = new("Segoe UI Variable Text, Segoe UI, Yu Gothic UI, Meiryo");
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas, monospace");

    private static SolidColorBrush Brush(byte r, byte g, byte b, byte a = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}

internal static class UiKit
{
    public static TextBlock Text(string value, double size, Brush color, FontWeight? weight = null, FontFamily? family = null)
    {
        var block = new TextBlock
        {
            Text = value,
            FontSize = size,
            Foreground = color,
            FontFamily = family ?? Theme.Sans,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (weight is not null) block.FontWeight = weight.Value;
        return block;
    }

    public static Border Surface(UIElement child, double radius, Brush? background = null, Brush? border = null, Thickness? padding = null)
    {
        return new Border
        {
            Child = child,
            CornerRadius = new CornerRadius(radius),
            Background = background ?? Theme.Card,
            BorderBrush = border ?? Theme.Line,
            BorderThickness = new Thickness(1),
            Padding = padding ?? new Thickness(0),
        };
    }

    public static Button Button(string label, bool primary, Action click, double height = 28, double fontSize = 11.5)
    {
        var background = primary ? Theme.Text : Theme.Card;
        var borderBrush = primary ? Theme.Text : Theme.Line2;
        var button = new Button
        {
            Content = label,
            Height = height,
            FontSize = fontSize,
            FontFamily = Theme.Sans,
            FontWeight = primary ? FontWeights.Medium : FontWeights.Normal,
            Foreground = primary ? Theme.Ink : Theme.Text,
            Background = background,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 0, 14, 0),
            MinWidth = 64,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = true,
            Template = ButtonTemplate(background, borderBrush),
        };
        button.Click += (_, _) => click();
        return button;
    }

    public static Border Selectable(string text, double size, Brush color, FontFamily? family = null, bool wrap = true)
    {
        var box = new TextBox
        {
            Text = text,
            FontSize = size,
            Foreground = color,
            FontFamily = family ?? Theme.Sans,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            AcceptsReturn = true,
            Padding = new Thickness(0),
            Margin = new Thickness(0),
            Cursor = Cursors.IBeam,
        };
        return new Border { Child = box };
    }

    private static ControlTemplate ButtonTemplate(Brush background, Brush borderBrush)
    {
        var border = new FrameworkElementFactory(typeof(Border), "PART_Border");
        border.SetValue(Border.BackgroundProperty, background);
        border.SetValue(Border.BorderBrushProperty, borderBrush);
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        border.SetValue(Border.SnapsToDevicePixelsProperty, true);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        // The template ignores Button.Padding, so wide labels need their own breathing room.
        presenter.SetValue(FrameworkElement.MarginProperty, new Thickness(14, 0, 14, 0));
        border.AppendChild(presenter);

        var template = new ControlTemplate(typeof(System.Windows.Controls.Button)) { VisualTree = border };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.86, "PART_Border"));
        template.Triggers.Add(hover);
        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(UIElement.OpacityProperty, 0.72, "PART_Border"));
        template.Triggers.Add(pressed);
        return template;
    }

    /// <summary>
    /// Quiet scrollbar: a hairline thumb on the dark ramp, no arrow buttons. Installed once on the
    /// application so every list, log and dialog scrolls the same way.
    /// </summary>
    public static ResourceDictionary ScrollBars()
    {
        var dictionary = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse("""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <Style TargetType="ScrollBar">
    <Setter Property="Width" Value="10" />
    <Setter Property="Background" Value="Transparent" />
    <Setter Property="OverridesDefaultStyle" Value="True" />
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ScrollBar">
          <Grid Background="Transparent">
            <Track x:Name="PART_Track" IsDirectionReversed="True">
              <Track.DecreaseRepeatButton>
                <RepeatButton x:Name="decrease" Command="ScrollBar.PageUpCommand" Focusable="False" Opacity="0" />
              </Track.DecreaseRepeatButton>
              <Track.Thumb>
                <Thumb Focusable="False">
                  <Thumb.Template>
                    <ControlTemplate TargetType="Thumb">
                      <Border x:Name="thumb" CornerRadius="3" Margin="2" Background="{DynamicResource ScrollThumbBrush}" />
                      <ControlTemplate.Triggers>
                        <Trigger Property="IsMouseOver" Value="True">
                          <Setter TargetName="thumb" Property="Background" Value="{DynamicResource ScrollThumbHoverBrush}" />
                        </Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
              <Track.IncreaseRepeatButton>
                <RepeatButton x:Name="increase" Command="ScrollBar.PageDownCommand" Focusable="False" Opacity="0" />
              </Track.IncreaseRepeatButton>
            </Track>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="Orientation" Value="Horizontal">
              <Setter TargetName="PART_Track" Property="Track.IsDirectionReversed" Value="False" />
              <Setter TargetName="decrease" Property="Command" Value="ScrollBar.PageLeftCommand" />
              <Setter TargetName="increase" Property="Command" Value="ScrollBar.PageRightCommand" />
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property="Orientation" Value="Horizontal">
        <Setter Property="Width" Value="Auto" />
        <Setter Property="Height" Value="10" />
      </Trigger>
    </Style.Triggers>
  </Style>
</ResourceDictionary>
""");
        dictionary["ScrollThumbBrush"] = new SolidColorBrush(Color.FromArgb(0x2e, 0xff, 0xff, 0xff));
        dictionary["ScrollThumbHoverBrush"] = new SolidColorBrush(Color.FromArgb(0x52, 0xff, 0xff, 0xff));
        return dictionary;
    }

    /// <summary>
    /// Makes a whole detail row its own click target, with the same hover band everywhere.
    /// The band hugs the row (horizontal inset only), so a row never grows taller than a plain one.
    /// </summary>
    public static Border Tappable(UIElement row, Action click, double topGap = 0)
    {
        var host = new Border
        {
            Child = row,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(4, 0, 4, 0),
            Margin = new Thickness(-4, topGap, -4, 0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
        };
        host.MouseEnter += (_, _) => host.Background = Theme.Raised;
        host.MouseLeave += (_, _) => host.Background = Brushes.Transparent;
        host.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return host;
    }

    public static Border Quiet(string label, Action click, double fontSize = 11)
    {        var text = Text(label, fontSize, Theme.Muted);
        var border = new Border { Child = text, Padding = new Thickness(2, 0, 2, 0), Cursor = Cursors.Hand };
        border.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        border.MouseEnter += (_, _) => text.Foreground = Theme.Text;
        border.MouseLeave += (_, _) => text.Foreground = Theme.Muted;
        return border;
    }

    public static Ellipse Lamp(MachineState state)
    {
        var brush = state switch
        {
            MachineState.Running => Theme.Positive,
            MachineState.NeedsSetup => Theme.Attention,
            MachineState.Unreachable => Theme.Attention,
            MachineState.Starting => Theme.Attention,
            _ => Theme.Off,
        };
        return new Ellipse { Width = 7, Height = 7, Fill = brush, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>Small indeterminate bar: motion that explains an ongoing operation.</summary>
    public static Canvas LoadingBar(double width = 56)
    {
        var canvas = new Canvas { Width = width, Height = 3, ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
        var track = new Border { Width = width, Height = 3, CornerRadius = new CornerRadius(2), Background = Theme.Line };
        var bar = new System.Windows.Shapes.Rectangle
        {
            Width = Math.Max(14, width * 0.4),
            Height = 3,
            RadiusX = 1.5,
            RadiusY = 1.5,
            Fill = Theme.Secondary,
        };
        Canvas.SetLeft(bar, -width);
        canvas.Children.Add(track);
        canvas.Children.Add(bar);
        var animation = new System.Windows.Media.Animation.DoubleAnimation
        {
            From = -width,
            To = width,
            Duration = TimeSpan.FromSeconds(1.1),
            RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
        };
        bar.BeginAnimation(Canvas.LeftProperty, animation);
        return canvas;
    }
}

/// <summary>Programmatic WPF application: one list window plus a tray icon.</summary>
internal sealed class DshApplication : Application
{
    private readonly string? _configPath;
    private MainWindow? _window;
    private TrayIcon? _tray;

    public DshApplication(string? configPath = null)
    {
        _configPath = configPath;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Resources.MergedDictionaries.Add(UiKit.ScrollBars());
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var config = LauncherConfig.Load(_configPath);
        _window = new MainWindow(config, _configPath);
        _tray = new TrayIcon(_window);
        _window.Show();
        _window.BeginRefresh();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SshTunnels.DisposeAll();
        base.OnExit(e);
    }
}

internal sealed class MainWindow : Window
{
    private readonly LauncherConfig _config;
    private readonly string? _configPath;
    private readonly Dictionary<string, MachineStatus> _statuses = new();
    private readonly Dictionary<string, (string Label, DateTime Started)> _busy = new();
    private readonly Dictionary<string, TextBlock> _busyLabels = new();
    private readonly StackPanel _list = new() { Margin = new Thickness(0) };
    private readonly TextBox _filter = new();
    private readonly Border _filterRow;
    private readonly TextBlock _summary = UiKit.Text("", 10.5, Theme.Muted, family: Theme.Mono);
    private readonly Canvas _statusProgress = UiKit.LoadingBar(48);
    private readonly DispatcherTimer _timer;
    private string? _selectedId;
    private DateTime _lastRemoteRefresh = DateTime.MinValue;
    private DateTime _lastRefresh = DateTime.MinValue;
    private DateTime _lastUpdateCheck = DateTime.MinValue;
    private DateTime _lastDshCheck = DateTime.MinValue;
    private bool _refreshing;
    private bool _checkingUpdate;
    private bool _updating;
    private bool _updatingDsh;
    private UpdateInfo? _update;
    private readonly Dictionary<string, DshVersionInfo> _dshCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _checkingDsh = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBlock _updateText = UiKit.Text("", 10.5, Theme.Positive, family: Theme.Mono);
    private readonly Border _updateHost;

    // Plugin page: one page per machine, so a long plugin list does not push the
    // machine list around (the detail card used to expand inline).
    private readonly Grid _listPage = new();
    private readonly Grid _pluginsPage = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel _pluginRows = new();
    private readonly TextBlock _pluginTitle = UiKit.Text("", 13, Theme.Text);
    private readonly TextBlock _pluginSub = UiKit.Text("", 10.5, Theme.Muted, family: Theme.Mono);
    private readonly TextBlock _pluginNote = UiKit.Text("", 10.5, Theme.Muted);
    private readonly Canvas _pluginProgress = UiKit.LoadingBar(48);
    private readonly Border _pluginActions = new();
    private readonly Dictionary<string, PluginReport> _pluginCache = new();
    private PluginReport? _pluginReport;
    private Machine? _pluginMachine;
    private string _pluginStatus = "";
    private string _pluginBusyLabel = "確認中…";
    private DateTime _pluginStarted = DateTime.UtcNow;
    private bool _pluginLoading;

    public event Action? Refreshed;
    public event Action<UpdateInfo>? UpdateFound;

    public LauncherConfig Config => _config;

    public UpdateInfo? AvailableUpdate => _update;

    /// <summary>Newer DSH version on the registry for the local machine, or null when current/unknown.</summary>
    public string? AvailableDshUpdate =>
        DshUpdateAvailable(_config.LocalMachine) ? DshInfoFor(_config.LocalMachine)?.Target : null;

    private bool DshUpdateAvailable(Machine machine) => DshInfoFor(machine) is { IsNewer: true, Target: not null };

    private DshVersionInfo? DshInfoFor(Machine machine) =>
        _dshCache.TryGetValue(machine.Id, out var info) ? info : null;

    public MainWindow(LauncherConfig config, string? configPath)
    {
        _config = config;
        _configPath = configPath;
        _selectedId = config.LocalMachine.Id;

        Title = "DSH Launcher";
        Width = 480;
        Height = 420;
        MinWidth = 420;
        MinHeight = 360;
        Background = Theme.Page;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = Theme.Sans;

        _updateHost = new Border
        {
            Child = _updateText,
            Cursor = Cursors.Hand,
            Padding = new Thickness(6, 0, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        _updateHost.MouseLeftButtonUp += (_, _) => { if (_update is not null && !_updating) _ = InstallUpdateAsync(_update); };
        _updateHost.MouseEnter += (_, _) => _updateText.Foreground = Theme.Text;
        _updateHost.MouseLeave += (_, _) => _updateText.Foreground = Theme.Positive;

        _filterRow = BuildFilterRow();
        _listPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _listPage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _listPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _listPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _listPage.Children.Add(_filterRow);
        Grid.SetRow(_filterRow, 0);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(10, 6, 6, 0),
            Content = _list,
        };
        _listPage.Children.Add(scroll);
        Grid.SetRow(scroll, 1);

        var bottom = BuildBottomBar();
        _listPage.Children.Add(bottom);
        Grid.SetRow(bottom, 2);

        var statusBar = BuildStatusBar();
        _listPage.Children.Add(statusBar);
        Grid.SetRow(statusBar, 3);

        BuildPluginsPage();

        var pages = new Grid();
        pages.Children.Add(_listPage);
        pages.Children.Add(_pluginsPage);
        Content = pages;
        SourceInitialized += (_, _) => DarkTitleBar(this);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _timer.Tick += async (_, _) =>
        {
            if (_updating) return;
            if (_pluginLoading)
            {
                // Same reason as the list: only the elapsed text, never a rebuild,
                // so the indeterminate bar keeps running.
                RenderPluginStatus();
            }
            if (_busy.Count > 0)
            {
                // Update only the elapsed text: rebuilding the list would restart
                // the indeterminate bar animation on every tick.
                UpdateBusyLabels();
                return;
            }
            if (!_checkingUpdate && (DateTime.UtcNow - _lastUpdateCheck).TotalHours >= 6)
            {
                _ = CheckForUpdatesAsync(manual: false, notify: true);
            }
            var localMachine = _config.LocalMachine;
            if (!_checkingDsh.Contains(localMachine.Id) && !_updatingDsh && (DateTime.UtcNow - _lastDshCheck).TotalHours >= 6)
            {
                _ = CheckDshVersionAsync(localMachine, manual: false);
            }
            if ((DateTime.UtcNow - _lastRefresh).TotalSeconds < 4) return;
            await RefreshAsync();
        };
        _timer.Start();

        Closed += (_, _) => _timer.Stop();

        // Check for updates a few seconds after startup so the window comes up instantly.
        _ = Task.Delay(TimeSpan.FromSeconds(6)).ContinueWith(_ =>
            Dispatcher.Invoke(() => _ = CheckForUpdatesAsync(manual: false, notify: true)));

        // DSH itself: show the local installed version as soon as the window is up.
        _ = CheckDshVersionAsync(_config.LocalMachine, manual: false);

        // Plugin versions feed the badge in the machine detail, so check the local
        // machine quietly instead of waiting for someone to open the page.
        _ = LoadPluginsAsync(_config.LocalMachine, refresh: true);
    }

    // ---------------------------------------------------------------- updates

    internal void RequestUpdateCheck() => _ = CheckForUpdatesAsync(manual: true, notify: false);

    /// <summary>Called from the tray balloon: re-uses the confirmation dialog and installs.</summary>
    internal void InstallAvailableUpdate()
    {
        if (_update is not null && !_updating) _ = InstallUpdateAsync(_update);
    }

    private async Task CheckForUpdatesAsync(bool manual, bool notify)
    {
        if (_checkingUpdate || _updating) return;
        _checkingUpdate = true;
        _lastUpdateCheck = DateTime.UtcNow;
        try
        {
            var info = await Updater.CheckAsync();
            if (info is null)
            {
                if (manual)
                {
                    ConfirmWindow.Info(this, "更新", "最新バージョンを確認できませんでした。ネットワーク接続を確認してください。");
                }
                return;
            }
            if (!info.IsNewer)
            {
                _update = null;
                UpdateUpdateUi();
                if (manual) ConfirmWindow.Info(this, "更新", $"最新版です（{AppInfo.Version}）。");
                return;
            }
            _update = info;
            UpdateUpdateUi();
            if (notify) UpdateFound?.Invoke(info);
        }
        finally
        {
            _checkingUpdate = false;
        }
    }

    private void UpdateUpdateUi()
    {
        if (_updating) return;
        if (_update is null)
        {
            _updateText.Text = "";
            _updateHost.Visibility = Visibility.Collapsed;
            return;
        }
        _updateText.Foreground = Theme.Positive;
        _updateText.Text = $"v{_update.Version} に更新";
        _updateHost.Visibility = Visibility.Visible;
    }

    private async Task InstallUpdateAsync(UpdateInfo info)
    {
        if (_updating) return;
        var confirmed = ConfirmWindow.Ask(this, $"v{info.Version} に更新しますか",
            "ダウンロードして検証したあと、アプリを終了して置き換え、新しいバージョンで再起動します。DSH 本体は停止しません。",
            $"現在 {AppInfo.Version} → v{info.Version}\n{info.AssetName}",
            "更新して再起動", "キャンセル");
        if (!confirmed) return;

        _updating = true;
        _updateHost.Visibility = Visibility.Visible;
        _statusProgress.Visibility = Visibility.Visible;
        _updateText.Text = "ダウンロード準備…";
        var progress = new Progress<(string Phase, double? Percent)>(value =>
        {
            _updateText.Foreground = Theme.Secondary;
            _updateText.Text = value.Percent is double percent
                ? $"{value.Phase} {percent:0}%"
                : value.Phase;
        });

        var result = await Updater.InstallAsync(info, progress);
        if (!result.Ok)
        {
            _updating = false;
            _statusProgress.Visibility = Visibility.Collapsed;
            UpdateUpdateUi();
            ConfirmWindow.Info(this, "更新", result.Message);
            return;
        }

        _updateText.Foreground = Theme.Secondary;
        _updateText.Text = "再起動します…";
        await Task.Delay(500);
        Application.Current.Shutdown();
    }

    // ------------------------------------------------------------ DSH updates

    internal void RequestDshUpdateCheck() => _ = CheckDshVersionAsync(_config.LocalMachine, manual: true);

    /// <summary>Called from the tray menu: confirm and update the local DSH.</summary>
    internal void InstallAvailableDshUpdate()
    {
        if (DshUpdateAvailable(_config.LocalMachine) && !_updatingDsh) _ = UpdateDshAsync(_config.LocalMachine);
    }

    /// <summary>Quietly checks each machine the first time its detail is expanded.</summary>
    private void EnsureDshCheck(Machine machine)
    {
        if (_dshCache.ContainsKey(machine.Id) || _checkingDsh.Contains(machine.Id)) return;
        if (_updatingDsh) return;
        _ = CheckDshVersionAsync(machine, manual: false);
    }

    /// <summary>Reads the installed and latest DSH versions; their comparison drives the detail row and links.</summary>
    private async Task CheckDshVersionAsync(Machine machine, bool manual)
    {
        if (_checkingDsh.Contains(machine.Id)) return;
        if (_updatingDsh) return;
        _checkingDsh.Add(machine.Id);
        if (machine.Kind == MachineKind.Local) _lastDshCheck = DateTime.UtcNow;
        try
        {
            DshVersionInfo info;
            try
            {
                info = await DshUpdates.CheckAsync(machine);
            }
            catch (Exception error)
            {
                info = new DshVersionInfo { Error = error.Message };
            }
            // A transient failure (offline registry, unreadable install) keeps the last known values,
            // so the detail does not flicker and still shows the installed version.
            var merged = MergeDshInfo(DshInfoFor(machine), info);
            _dshCache[machine.Id] = merged;
            _checkingDsh.Remove(machine.Id);
            if (_busy.Count == 0) RebuildList();
            if (!manual) return;
            var title = machine.Kind == MachineKind.Local ? "DSH の更新" : $"{machine.DisplayName} の DSH";
            if (info.Error is not null) ConfirmWindow.Info(this, title, info.Error);
            else if (merged.IsNewer)
            {
                if (ConfirmDshUpdate(machine, merged)) await ApplyDshUpdateAsync(machine, merged);
            }
            else ConfirmWindow.Info(this, title, $"最新です（DSH {merged.Current}）。");
        }
        finally
        {
            _checkingDsh.Remove(machine.Id);
        }
    }

    private static DshVersionInfo MergeDshInfo(DshVersionInfo? previous, DshVersionInfo next)
    {
        var current = next.Current ?? previous?.Current;
        var target = next.Target ?? previous?.Target;
        var channel = next.Target is not null ? next.Channel : previous?.Channel;
        var newer = current is not null && target is not null && DshUpdates.Compare(target, current) > 0;
        return new DshVersionInfo
        {
            Current = current,
            Target = target,
            Channel = channel,
            Tags = next.Tags.Count > 0 ? next.Tags : previous?.Tags ?? next.Tags,
            IsNewer = newer,
            Error = next.Error,
        };
    }

    /// <summary>Dist-tag shown beside a version; `latest` needs no label.</summary>
    private static string ChannelLabel(string? channel) =>
        string.IsNullOrEmpty(channel) || channel.Equals("latest", StringComparison.OrdinalIgnoreCase)
            ? ""
            : $"（{channel}）";

    /// <summary>Confirmation dialog for a newer DSH on that machine (local or over SSH).</summary>
    private bool ConfirmDshUpdate(Machine machine, DshVersionInfo info)
    {
        var current = info.Current!;
        var latest = info.Target!;
        var channel = info.Channel;
        var title = machine.Kind == MachineKind.Local ? "DSH の更新" : $"{machine.DisplayName} の DSH";
        var receipt = $"現在 {current} → {latest}{ChannelLabel(channel)}\n{DshUpdates.InstallCommandLine(latest)}";
        var body = $"DSH {latest}{ChannelLabel(channel)} が利用可能です（現在 {current}）。\n\n";
        body += machine.Kind == MachineKind.Local
            ? "DSH を停止して npm install -g を実行し、終わったら起動し直します。実行中のセッションは中断され、ページは再接続します。"
            : $"{machine.DisplayName} で SSH 経由で DSH を停止して npm install -g を実行し、終わったら起動し直します。実行中のセッションは中断され、ページは再接続します。";
        if (DshUpdates.IsPrerelease(latest))
        {
            body += $"\n\n{latest} はプレリリースです（{channel ?? "latest"} チャネル）。";
        }
        return ConfirmWindow.Ask(this, title, body, receipt, "DSH を更新");
    }

    /// <summary>Confirm, then stop → npm install -g → verify → start DSH on the selected machine.</summary>
    private async Task UpdateDshAsync(Machine machine)
    {
        if (_updatingDsh) return;
        var info = DshInfoFor(machine);
        if (info is not { IsNewer: true, Target: not null, Current: not null })
        {
            await CheckDshVersionAsync(machine, manual: true);
            return;
        }

        if (!ConfirmDshUpdate(machine, info)) return;
        await ApplyDshUpdateAsync(machine, info);
    }

    private async Task ApplyDshUpdateAsync(Machine machine, DshVersionInfo info)
    {
        if (_updatingDsh) return;
        var current = info.Current!;
        var latest = info.Target!;
        _updatingDsh = true;
        _statusProgress.Visibility = Visibility.Visible;
        _busy[machine.Id] = ("DSH 更新", DateTime.UtcNow);
        RebuildList();

        string message;
        try
        {
            var result = await DshUpdates.InstallAsync(machine, latest);
            message = result.Message;
            var installed = machine.Kind == MachineKind.Local
                ? DshUpdates.CachedVersion
                : await DshUpdates.VersionAsync(machine);
            if (machine.Kind == MachineKind.Local) _lastDshCheck = DateTime.UtcNow;
            var nextCurrent = installed ?? current;
            var stillNewer = DshUpdates.Compare(latest, nextCurrent) > 0;
            var previous = DshInfoFor(machine);
            // A successful install clears the offer; a failed verification keeps it for a retry.
            _dshCache[machine.Id] = new DshVersionInfo
            {
                Current = nextCurrent,
                Target = stillNewer ? latest : nextCurrent,
                Channel = stillNewer ? previous?.Channel : null,
                Tags = previous?.Tags ?? new Dictionary<string, string>(),
                IsNewer = stillNewer,
                Error = null,
            };
        }
        catch (Exception error)
        {
            message = error.Message;
        }
        finally
        {
            _busy.Remove(machine.Id);
            _updatingDsh = false;
            _statusProgress.Visibility = Visibility.Collapsed;
        }

        await RefreshAsync();
        var title = machine.Kind == MachineKind.Local ? "DSH の更新" : $"{machine.DisplayName} の DSH";
        ConfirmWindow.Info(this, title, message);
    }

    private Border BuildFilterRow()
    {
        _filter.FontSize = 11.5;
        _filter.FontFamily = Theme.Sans;
        _filter.Background = Theme.Deep;
        _filter.Foreground = Theme.Text;
        _filter.CaretBrush = Theme.Text;
        _filter.BorderBrush = Theme.Line;
        _filter.BorderThickness = new Thickness(1);
        _filter.Padding = new Thickness(8, 3, 8, 3);
        _filter.TextChanged += (_, _) => RebuildList();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(_filter);
        var count = UiKit.Text("", 10.5, Theme.Muted, family: Theme.Mono);
        count.Margin = new Thickness(8, 0, 0, 0);
        count.Tag = "count";
        Grid.SetColumn(count, 1);
        grid.Children.Add(count);
        var border = new Border
        {
            Padding = new Thickness(10, 6, 10, 6),
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = grid,
        };
        return border;
    }

    private Border BuildBottomBar()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var add = UiKit.Quiet("+ マシンを追加", AddMachine);
        grid.Children.Add(add);
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        // Both actions follow the selected row: the auth URL is issued for it, and its PWA is opened.
        right.Children.Add(UiKit.Button("認証 URL", false, () => _ = IssueAuthUrlAsync(Selected()), 28, 11.5));
        right.Children.Add(new Border { Width = 8 });
        var pwa = UiKit.Button("PWA を開く", true, OpenPwa, 28, 11.5);
        pwa.ToolTip = "選択中のマシンの PWA を開きます";
        right.Children.Add(pwa);
        right.Children.Add(new Border { Width = 16 });
        right.Children.Add(UiKit.Quiet("ログ", () => ShowLogs(Selected())));
        right.Children.Add(new Border { Width = 12 });
        right.Children.Add(UiKit.Quiet("設定", OpenConfig));
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        return new Border
        {
            Padding = new Thickness(10, 6, 10, 6),
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = grid,
        };
    }

    private Border BuildStatusBar()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(_summary);
        Grid.SetColumn(_updateHost, 1);
        grid.Children.Add(_updateHost);
        _statusProgress.Visibility = Visibility.Collapsed;
        _statusProgress.Margin = new Thickness(8, 0, 8, 0);
        var progressHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
        progressHost.Children.Add(_statusProgress);
        Grid.SetColumn(progressHost, 2);
        grid.Children.Add(progressHost);
        var version = UiKit.Text(AppInfo.Version, 10.5, Theme.Muted, family: Theme.Mono);
        Grid.SetColumn(version, 3);
        grid.Children.Add(version);
        return new Border
        {
            Background = Theme.Deep,
            Padding = new Thickness(10, 5, 10, 5),
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = grid,
        };
    }

    private Machine Selected() => _config.Find(_selectedId ?? "") ?? _config.LocalMachine;

    public void BeginRefresh() => _ = RefreshAsync();

    private void SetStatusProgress(bool visible)
    {
        _statusProgress.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible) _summary.Text = "更新中…";
    }

    public async Task RefreshAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        SetStatusProgress(true);
        try
        {
            var refreshRemotes = (DateTime.UtcNow - _lastRemoteRefresh).TotalSeconds > 15;
            foreach (var machine in _config.Machines.ToList())
            {
                if (machine.Kind == MachineKind.Ssh && !refreshRemotes && _statuses.ContainsKey(machine.Id)) continue;
                if (_busy.ContainsKey(machine.Id)) continue;
                try
                {
                    _statuses[machine.Id] = await MachineOps.StatusAsync(machine);
                }
                catch (Exception error)
                {
                    _statuses[machine.Id] = new MachineStatus
                    {
                        State = MachineState.Unreachable,
                        Port = machine.Port,
                        Error = error.Message,
                        Url = machine.TargetUrl,
                        Command = MachineOps.DisplayCommand(machine, "status"),
                    };
                }
            }
            if (refreshRemotes) _lastRemoteRefresh = DateTime.UtcNow;
            // A read-only config directory must not stop refreshes (the running instance owns the file).
            try { _config.Save(_configPath); } catch { /* best-effort cache write */ }
            _lastRefresh = DateTime.UtcNow;
            RebuildList();
            Refreshed?.Invoke();
        }
        finally
        {
            _refreshing = false;
            SetStatusProgress(false);
        }
    }

    private void UpdateBusyLabels()
    {
        foreach (var (id, operation) in _busy)
        {
            if (_busyLabels.TryGetValue(id, out var label))
                label.Text = $"{operation.Label}中 {Math.Max(0, (DateTime.UtcNow - operation.Started).TotalSeconds):0}s";
        }
    }

    private void RebuildList()
    {
        _list.Children.Clear();
        _busyLabels.Clear();
        var query = _filter.Text.Trim();
        var machines = _config.Machines
            .Where(m => query.Length == 0 || m.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();

        _filterRow.Visibility = _config.Machines.Count > 8 ? Visibility.Visible : Visibility.Collapsed;
        if (_filterRow.Child is Grid grid)
        {
            foreach (var child in grid.Children.OfType<TextBlock>())
            {
                if (child.Tag as string == "count") child.Text = $"{machines.Count} / {_config.Machines.Count}";
            }
        }

        var groups = new (string Title, Func<MachineStatus, bool> Match)[]
        {
            ("稼働中", s => s.State == MachineState.Running || s.State == MachineState.Starting),
            ("要対応", s => s.State is MachineState.NeedsSetup or MachineState.Unreachable),
            ("停止", s => s.State is MachineState.Stopped or MachineState.Unknown),
        };

        foreach (var (title, match) in groups)
        {
            var members = machines.Where(m => match(Status(m))).ToList();
            if (members.Count == 0) continue;
            var label = UiKit.Text(title, 10.5, Theme.Muted);
            label.Margin = new Thickness(2, 8, 2, 5);
            _list.Children.Add(label);
            foreach (var machine in members)
            {
                _list.Children.Add(BuildRow(machine));
                if (machine.Id == _selectedId) _list.Children.Add(BuildDetail(machine));
            }
        }

        var running = _config.Machines.Count(m => Status(m).State == MachineState.Running);
        var attention = _config.Machines.Count(m => Status(m).State is MachineState.NeedsSetup or MachineState.Unreachable);
        _summary.Text = $"{_config.Machines.Count} 台中 {running} 台稼働 · {attention} 台要対応";
    }

    private MachineStatus Status(Machine machine) =>
        _statuses.TryGetValue(machine.Id, out var status) ? status : new MachineStatus { State = MachineState.Unknown, Port = machine.Port };

    public MachineStatus StatusOf(Machine machine) => Status(machine);

    private Border BuildRow(Machine machine)
    {
        var status = Status(machine);
        var selected = machine.Id == _selectedId;
        var grid = new Grid { Height = 38 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var lamp = UiKit.Lamp(status.State);
        lamp.Margin = new Thickness(0, 0, 8, 0);
        grid.Children.Add(lamp);

        var nameCell = new Grid();
        nameCell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var name = UiKit.Text(machine.DisplayName, 12.5, selected ? Theme.Text : Theme.Secondary);
        Grid.SetColumn(name, 0);
        nameCell.Children.Add(name);
        Grid.SetColumn(nameCell, 1);
        grid.Children.Add(nameCell);

        var busy = _busy.TryGetValue(machine.Id, out var operation);
        var stateText = busy
            ? $"{operation.Label}中 {Math.Max(0, (DateTime.UtcNow - operation.Started).TotalSeconds):0}s"
            : status.StateText;
        if (!busy && status.State == MachineState.Running && status.Uptime is not null)
            stateText += $" {status.Uptime.Value:h\\:mm\\:ss}";
        if (!busy && status.LatencyMs is not null && machine.Kind == MachineKind.Ssh) stateText += $" {status.LatencyMs} ms";
        var state = UiKit.Text(stateText, 11, Theme.Muted, family: Theme.Mono);
        if (busy) _busyLabels[machine.Id] = state;
        state.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(state, 2);
        grid.Children.Add(state);

        if (busy)
        {
            var bar = UiKit.LoadingBar();
            bar.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(bar, 3);
            grid.Children.Add(bar);
        }
        else if (selected)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 2, 0) };
            if (status.State == MachineState.Running)
            {
                actions.Children.Add(UiKit.Button("再起動", true, () => Act(machine, "restart", true)));
                actions.Children.Add(new Border { Width = 8 });
                actions.Children.Add(UiKit.Button("停止", false, () => Act(machine, "stop", true)));
            }
            else if (status.State == MachineState.NeedsSetup && machine.Kind == MachineKind.Ssh)
            {
                actions.Children.Add(UiKit.Button("セットアップ", true, () => Setup(machine)));
                actions.Children.Add(new Border { Width = 8 });
                actions.Children.Add(UiKit.Button("再検出", false, () => _ = RefreshAsync()));
            }
            else
            {
                actions.Children.Add(UiKit.Button("起動", true, () => Act(machine, "start", false)));
            }
            Grid.SetColumn(actions, 3);
            grid.Children.Add(actions);
        }

        var border = new Border
        {
            Child = grid,
            Height = 38,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 0, 0, 2),
            Background = selected ? Theme.Raised : Brushes.Transparent,
            BorderBrush = selected ? Theme.Line : Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
        };
        border.MouseLeftButtonUp += (_, _) => { _selectedId = machine.Id; RebuildList(); };
        border.ContextMenu = BuildRowMenu(machine);
        return border;
    }

    private ContextMenu BuildRowMenu(Machine machine)
    {
        var menu = new ContextMenu
        {
            Background = Theme.Card,
            Foreground = Theme.Text,
            BorderBrush = Theme.Line2,
        };
        void Item(string header, Action action)
        {
            var item = new MenuItem { Header = header, Foreground = Theme.Text, Background = Theme.Card };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Item("名前を変更…", () => Rename(machine));
        Item("ブラウザで開く", () => OpenUrl(machine));
        Item("認証 URL を発行…", () => _ = IssueAuthUrlAsync(machine));
        menu.Items.Add(new Separator());
        Item("起動", () => Act(machine, "start", false));
        Item("再起動", () => Act(machine, "restart", true));
        Item("停止", () => Act(machine, "stop", true));
        menu.Items.Add(new Separator());
        Item("ログを開く", () => ShowLogs(machine));
        if (machine.Kind == MachineKind.Ssh)
        {
            Item("DSH をセットアップ…", () => SetupFull(machine));
            Item("ヘルパーを配置", () => Setup(machine));
        }
        Item("設定ファイルを開く", OpenConfig);
        return menu;
    }

    private Border BuildDetail(Machine machine)
    {
        var status = Status(machine);
        var stack = new StackPanel();
        var url = UiKit.Text(machine.TargetUrl, 11, Theme.Secondary, family: Theme.Mono);
        var urlRow = new Grid();
        urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        urlRow.Children.Add(url);
        var copy = UiKit.Quiet("コピー", () => Clipboard.SetText(machine.TargetUrl), 10.5);
        Grid.SetColumn(copy, 1);
        urlRow.Children.Add(copy);
        stack.Children.Add(UiKit.Tappable(urlRow, () => Clipboard.SetText(machine.TargetUrl)));

        var facts = new List<string>();
        if (status.Pid is not null) facts.Add($"PID {status.Pid}");
        facts.Add($"ポート {machine.Port}");
        if (status.MemoryMb is not null) facts.Add($"メモリ {status.MemoryMb} MB");
        if (status.NodeVersion is not null) facts.Add($"Node {status.NodeVersion}");
        if (status.DshInstalled == false) facts.Add("dsh 未導入");
        if (status.DshHome is not null) facts.Add(status.DshHome == true ? "~/.dsh あり" : "~/.dsh なし");
        if (status.Error is not null) facts.Add(status.Error);
        var factsText = UiKit.Text(string.Join(" · ", facts), 10.5, Theme.Muted, family: Theme.Mono);
        factsText.Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(factsText);

        // DSH itself: installed version, the newer one when published, and one action per machine.
        EnsureDshCheck(machine);
        var dshRow = new Grid();
        dshRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        dshRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dshRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var dshLabel = UiKit.Text("DSH", 10.5, Theme.Muted);
        dshLabel.Margin = new Thickness(0, 0, 8, 0);
        dshRow.Children.Add(dshLabel);

        var dshInfo = DshInfoFor(machine);
        var checking = _checkingDsh.Contains(machine.Id);
        TextBlock versionText;
        if (dshInfo is null || (dshInfo.Current is null && checking))
        {
            versionText = UiKit.Text("確認中…", 10.5, Theme.Muted);
        }
        else if (dshInfo.Current is null)
        {
            versionText = UiKit.Text("バージョンを確認できません", 10.5, Theme.Muted);
            if (!string.IsNullOrEmpty(dshInfo.Error)) versionText.ToolTip = dshInfo.Error;
        }
        else if (dshInfo.IsNewer)
        {
            versionText = UiKit.Text($"{dshInfo.Current} → {dshInfo.Target}{ChannelLabel(dshInfo.Channel)}", 10.5, Theme.Attention, FontWeights.Medium, Theme.Mono);
        }
        else if (dshInfo.Target is null)
        {
            versionText = UiKit.Text($"{dshInfo.Current}（最新を確認できません）", 10.5, Theme.Muted, family: Theme.Mono);
            if (!string.IsNullOrEmpty(dshInfo.Error)) versionText.ToolTip = dshInfo.Error;
        }
        else
        {
            versionText = UiKit.Text($"{dshInfo.Current}（最新）", 10.5, Theme.Secondary, family: Theme.Mono);
        }
        Grid.SetColumn(versionText, 1);
        dshRow.Children.Add(versionText);

        Action dshAction;
        if (dshInfo is { IsNewer: true })
        {
            var update = UiKit.Button("DSH を更新", true, () => _ = UpdateDshAsync(machine), 26, 11);
            Grid.SetColumn(update, 2);
            dshRow.Children.Add(update);
            dshAction = () => _ = UpdateDshAsync(machine);
        }
        else
        {
            var check = UiKit.Quiet("更新を確認", () => _ = CheckDshVersionAsync(machine, manual: true), 10.5);
            Grid.SetColumn(check, 2);
            dshRow.Children.Add(check);
            dshAction = () => _ = CheckDshVersionAsync(machine, manual: true);
        }
        stack.Children.Add(UiKit.Tappable(dshRow, dshAction, 7));

        var pluginRow = new Grid();
        pluginRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pluginRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pluginRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var pluginLabel = UiKit.Text("プラグイン", 10.5, Theme.Muted);
        pluginLabel.Margin = new Thickness(0, 0, 8, 0);
        pluginRow.Children.Add(pluginLabel);

        TextBlock pluginSummary;
        if (_pluginCache.TryGetValue(machine.Id, out var plugins))
        {
            pluginSummary = plugins.Error is not null
                ? UiKit.Text("確認できません", 10.5, Theme.Muted)
                : plugins.OutdatedCount > 0
                    ? UiKit.Text($"{plugins.Packages.Count} 件 · 更新 {plugins.OutdatedCount} 件", 10.5, Theme.Attention, FontWeights.Medium, Theme.Mono)
                    : UiKit.Text($"{plugins.Packages.Count} 件 · 最新", 10.5, Theme.Secondary, family: Theme.Mono);
        }
        else
        {
            pluginSummary = UiKit.Text("更新を確認", 10.5, Theme.Muted);
        }
        Grid.SetColumn(pluginSummary, 1);
        pluginRow.Children.Add(pluginSummary);

        var openPlugins = UiKit.Button("開く", false, () => ShowPlugins(machine), 28, 10.5);
        openPlugins.MinWidth = 64;
        openPlugins.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(openPlugins, 2);
        pluginRow.Children.Add(openPlugins);
        stack.Children.Add(UiKit.Tappable(pluginRow, () => ShowPlugins(machine), 7));

        var receiptGrid = new Grid();
        receiptGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        receiptGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        receiptGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var receiptLabel = UiKit.Text("実行されるコマンド", 10.5, Theme.Muted);
        receiptLabel.Margin = new Thickness(0, 0, 8, 0);
        receiptGrid.Children.Add(receiptLabel);
        var receipt = UiKit.Text(status.Command ?? MachineOps.DisplayCommand(machine, "restart"), 10.5, Theme.Text, family: Theme.Mono);
        Grid.SetColumn(receipt, 1);
        receiptGrid.Children.Add(receipt);
        var receiptCopy = UiKit.Quiet("コピー", () => Clipboard.SetText(receipt.Text), 10.5);
        Grid.SetColumn(receiptCopy, 2);
        receiptGrid.Children.Add(receiptCopy);
        stack.Children.Add(new Border
        {
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 6, 0, 0),
            Margin = new Thickness(0, 6, 0, 0),
            Child = UiKit.Tappable(receiptGrid, () => Clipboard.SetText(receipt.Text)),
        });

        var detail = UiKit.Surface(stack, 7, Theme.Card, Theme.Line, new Thickness(10, 8, 10, 8));
        detail.Margin = new Thickness(15, 3, 0, 4);
        return detail;
    }

    // ---------------------------------------------------------------- plugins

    private void BuildPluginsPage()
    {
        _pluginsPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _pluginsPage.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _pluginsPage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titles = new StackPanel();
        var back = UiKit.Quiet("← マシン一覧", ShowList, 11.5);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.Margin = new Thickness(-2, 0, 0, 5);
        titles.Children.Add(back);
        titles.Children.Add(_pluginTitle);
        titles.Children.Add(_pluginSub);
        header.Children.Add(titles);

        var check = UiKit.Button("更新を確認", false, () => _ = LoadPluginsAsync(_pluginMachine, refresh: true), 28, 10.5);
        check.VerticalAlignment = VerticalAlignment.Bottom;
        check.Margin = new Thickness(8, 0, 0, 1);
        Grid.SetColumn(check, 1);
        header.Children.Add(check);

        var headerHost = new Border
        {
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 8, 12, 10),
            Child = header,
        };
        _pluginsPage.Children.Add(headerHost);
        Grid.SetRow(headerHost, 0);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(10, 6, 10, 0),
            Content = _pluginRows,
        };
        _pluginsPage.Children.Add(scroll);
        Grid.SetRow(scroll, 1);

        _pluginProgress.Visibility = Visibility.Collapsed;
        _pluginNote.VerticalAlignment = VerticalAlignment.Center;
        _pluginNote.Margin = new Thickness(8, 0, 0, 0);

        var status = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        status.Children.Add(_pluginProgress);
        status.Children.Add(_pluginNote);

        var footer = new Grid();
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(status);
        Grid.SetColumn(_pluginActions, 1);
        footer.Children.Add(_pluginActions);

        var footerHost = new Border
        {
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 8, 12, 10),
            Child = footer,
        };
        _pluginsPage.Children.Add(footerHost);
        Grid.SetRow(footerHost, 2);
    }

    private void ShowPlugins(Machine machine)
    {
        _pluginMachine = machine;
        _listPage.Visibility = Visibility.Collapsed;
        _pluginsPage.Visibility = Visibility.Visible;

        if (_pluginCache.TryGetValue(machine.Id, out var cached))
        {
            _pluginReport = cached;
            _pluginStatus = cached.Error ?? (cached.OutdatedCount > 0 ? "更新の反映には DSH の再起動が必要です" : "すべて最新です");
            RebuildPlugins();
            RenderPluginStatus();
            return;
        }

        _ = LoadPluginsAsync(machine, refresh: false);
    }

    private void ShowList()
    {
        _pluginsPage.Visibility = Visibility.Collapsed;
        _listPage.Visibility = Visibility.Visible;
        RebuildList();
    }

    private async Task LoadPluginsAsync(Machine? machine, bool refresh)
    {
        if (machine is null || _pluginLoading) return;
        _pluginMachine = machine;

        if (!refresh && _pluginCache.TryGetValue(machine.Id, out var cached))
        {
            _pluginReport = cached;
            RebuildPlugins();
            return;
        }

        if (!refresh)
        {
            _pluginReport = null;
            _pluginStatus = "";
            RebuildPlugins();
        }

        _pluginLoading = true;
        _pluginStarted = DateTime.UtcNow;
        _pluginBusyLabel = "プラグインの一覧を読み込み中…";
        RenderPluginStatus();

        IProgress<string> progress = new Progress<string>(text =>
        {
            _pluginBusyLabel = text;
            RenderPluginStatus();
        });

        var report = await Plugins.CheckAsync(machine, progress.Report);
        _pluginLoading = false;
        _pluginCache[machine.Id] = report;
        _pluginReport = report;
        _pluginStatus = report.Error ?? (report.OutdatedCount > 0 ? "更新の反映には DSH の再起動が必要です" : "すべて最新です");
        RebuildPlugins();
        RenderPluginStatus();

        // The detail card shows the counts too, so refresh it when this machine is open.
        if (_selectedId == machine.Id) RebuildList();
    }

    private void RebuildPlugins()
    {
        _pluginRows.Children.Clear();
        var machine = _pluginMachine;
        if (machine is null) return;

        var report = _pluginReport;
        _pluginTitle.Text = machine.DisplayName;

        var parts = new List<string> { $"プロファイル {machine.Profile}" };
        if (report is not null && report.Error is null)
        {
            parts.Add(report.Packages.Count == 0 ? "0 件" : $"{report.Packages.Count} 件");
            if (report.OutdatedCount > 0) parts.Add($"更新 {report.OutdatedCount} 件");
            if (!string.IsNullOrEmpty(report.DshVersion)) parts.Add($"DSH {report.DshVersion} と互換");
        }
        _pluginSub.Text = string.Join(" · ", parts);

        if (report is null || report.Error is not null)
        {
            if (report?.Error is not null)
            {
                var message = UiKit.Selectable(report.Error, 11, Theme.Attention);
                message.Margin = new Thickness(2, 6, 2, 6);
                _pluginRows.Children.Add(message);
            }
            else if (!_pluginLoading)
            {
                _pluginRows.Children.Add(UiKit.Text("プラグインを読み込んでいません。", 11, Theme.Muted));
            }

            UpdatePluginActions(report);
            return;
        }

        if (report.Packages.Count == 0)
        {
            _pluginRows.Children.Add(UiKit.Text("プラグインはありません。", 11, Theme.Muted));
            UpdatePluginActions(report);
            return;
        }

        foreach (var entry in report.Packages)
        {
            _pluginRows.Children.Add(BuildPluginRow(machine, entry));
        }

        UpdatePluginActions(report);
    }

    private Border BuildPluginRow(Machine machine, PluginEntry entry)
    {
        var grid = new Grid { Height = 36 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var name = UiKit.Text(entry.Name, 11.5, entry.Outdated ? Theme.Text : Theme.Secondary, family: Theme.Mono);
        name.ToolTip = entry.Spec;
        grid.Children.Add(name);

        var version = UiKit.Text(
            entry.VersionText,
            10.5,
            entry.Outdated ? Theme.Attention : Theme.Secondary,
            entry.Outdated ? FontWeights.Medium : null,
            Theme.Mono);
        if (entry.Blocked is not null)
        {
            version.ToolTip = $"最新の {entry.LatestPublished} は {entry.Blocked} が必要です。" +
                (entry.Latest is null ? "この DSH で使える版が見つかりません。" : "互換の版を表示しています。");
        }
        version.Margin = new Thickness(10, 0, 10, 0);
        version.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(version, 1);
        grid.Children.Add(version);

        if (entry.Outdated)
        {
            var update = UiKit.Button("更新", false, () => _ = UpdatePluginsAsync(machine, new[] { entry }), 24, 10.5);
            update.MinWidth = 56;
            update.Padding = new Thickness(10, 0, 10, 0);
            Grid.SetColumn(update, 2);
            grid.Children.Add(update);
        }
        else
        {
            var state = UiKit.Text(
                entry.Ahead ? "先行版"
                    : entry.OlderThanLatest ? "互換版"
                    : entry.IncompatibleLatest ? "非互換"
                    : entry.FromRegistry ? "最新"
                    : entry.SourceLabel,
                10,
                Theme.Muted);
            state.MinWidth = 56;
            state.TextAlignment = TextAlignment.Right;
            state.HorizontalAlignment = HorizontalAlignment.Right;
            state.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(state, 2);
            grid.Children.Add(state);
        }

        return new Border
        {
            BorderBrush = Theme.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(2, 0, 2, 0),
            Child = grid,
        };
    }

    private void UpdatePluginActions(PluginReport? report)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var outdated = report?.Packages.Where(package => package.Outdated).ToList() ?? new List<PluginEntry>();
        if (outdated.Count > 0)
        {
            stack.Children.Add(UiKit.Button(
                outdated.Count == 1 ? "更新" : $"すべて更新（{outdated.Count}）",
                true,
                () => _ = UpdatePluginsAsync(_pluginMachine!, outdated),
                28,
                11.5));
        }

        var restart = UiKit.Button("再起動", false, () => { if (_pluginMachine is not null) Act(_pluginMachine, "restart", true); }, 28, 10.5);
        restart.Margin = new Thickness(8, 0, 0, 0);
        restart.VerticalAlignment = VerticalAlignment.Center;
        stack.Children.Add(restart);

        _pluginActions.Child = stack;
        _pluginActions.VerticalAlignment = VerticalAlignment.Center;
    }

    private async Task UpdatePluginsAsync(Machine machine, IReadOnlyList<PluginEntry> picks)
    {
        if (_pluginLoading || picks.Count == 0) return;

        // DSH は更新で pnpm が触ったプラグインが非互換だと操作全体を拒否する。
        // 既に非互換で更新先があるプラグインを先に更新し、無関係な更新が巻き込まれるのを防ぐ。
        var landmines = _pluginReport?.Packages.Where(entry => entry.Outdated && entry.IncompatibleInstalled)
            ?? Enumerable.Empty<PluginEntry>();
        var targets = picks.Concat(landmines)
            .GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(entry => entry.IncompatibleInstalled ? 0 : 1)
            .ToList();
        var added = targets
            .Where(target => !picks.Any(pick => string.Equals(pick.Name, target.Name, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        var note = added.Count == 0
            ? ""
            : $"\nDSH {_pluginReport?.DshVersion} と非互換の {string.Join("、", added.Select(entry => entry.Name))} も先に更新します。";

        var plan = string.Join("\n", targets.Select(target => $"dsh plugin --profile {machine.Profile} add {target.Name}@{target.Latest}"));
        var confirm = ConfirmWindow.Ask(this,
            targets.Count == 1 ? $"{targets[0].Name} を更新しますか" : $"プラグイン {targets.Count} 件を更新しますか",
            targets.Count == 1
                ? $"{targets[0].InstalledText} から {targets[0].Latest} に更新します。{CompatibilityNote()}{note}"
                : $"選んだプラグインを DSH と互換の版にします。{CompatibilityNote()}{note}",
            plan + "\n\n反映には DSH の再起動が必要です。",
            targets.Count == 1 ? "更新" : $"{targets.Count} 件を更新");
        if (!confirm) return;

        _pluginLoading = true;
        _pluginStarted = DateTime.UtcNow;
        _pluginBusyLabel = "更新中…";
        RenderPluginStatus();

        IProgress<string> progress = new Progress<string>(text =>
        {
            _pluginBusyLabel = text;
            RenderPluginStatus();
        });

        var (ok, message) = await Plugins.UpdateAsync(machine, targets, progress.Report);
        _pluginLoading = false;
        _pluginStatus = ok ? message : "";

        await LoadPluginsAsync(machine, refresh: true);

        if (!ok)
        {
            ConfirmWindow.Info(this, machine.DisplayName, message);
        }
    }

    /// <summary>Which DSH the offered versions were checked against, for the confirmation body.</summary>
    private string CompatibilityNote()
    {
        var runtime = _pluginReport?.DshVersion;
        return string.IsNullOrEmpty(runtime)
            ? "互換性は DSH が検査し、合わなければ元に戻ります。"
            : $"DSH {runtime} と互換の最新版を選んでいます。互換性は DSH が検査し、合わなければ元に戻ります。";
    }

    private void RenderPluginStatus()
    {
        _pluginProgress.Visibility = _pluginLoading ? Visibility.Visible : Visibility.Collapsed;
        _pluginNote.Foreground = _pluginLoading ? Theme.Muted : Theme.Secondary;
        _pluginNote.Text = _pluginLoading
            ? $"{_pluginBusyLabel} {(DateTime.UtcNow - _pluginStarted).TotalSeconds:0}s"
            : _pluginStatus;
    }

    private async void Act(Machine machine, string verb, bool confirm)
    {
        var status = Status(machine);
        if (confirm && status.State == MachineState.Running)
        {
            var ok = ConfirmWindow.Ask(this, $"{machine.DisplayName} を{(verb == "restart" ? "再起動" : "停止")}しますか",
                verb == "restart"
                    ? "実行中のセッションは中断され、ページは再接続します。停止と起動で最大 90 秒かかります。"
                    : "実行中のセッションは中断されます。",
                MachineOps.DisplayCommand(machine, verb), verb == "restart" ? "再起動" : "停止");
            if (!ok) return;
        }

        var label = verb == "start" ? "起動" : verb == "restart" ? "再起動" : "停止";
        _busy[machine.Id] = (label, DateTime.UtcNow);
        RebuildList();
        var (success, message) = await MachineOps.ActionAsync(machine, verb);
        _busy.Remove(machine.Id);
        _statuses[machine.Id] = await MachineOps.StatusAsync(machine);
        _lastRemoteRefresh = DateTime.MinValue;
        RebuildList();
        Refreshed?.Invoke();
        if (!success)
        {
            ConfirmWindow.Info(this, $"{machine.DisplayName}", message);
        }
    }

    private async void Setup(Machine machine)
    {
        var status = Status(machine);
        var needsInstall = machine.Kind == MachineKind.Ssh &&
                           (status.DshInstalled == false || !NodeIsSupported(status.NodeVersion));
        if (needsInstall)
        {
            var plan = string.Join("\n", RemoteSetup.Plan(machine));
            var proceed = ConfirmWindow.Ask(this, $"{machine.DisplayName} に DSH をセットアップしますか",
                "Node 24.9 以上（無ければ導入）と dsh を導入し、操作ヘルパーを配置します。変更は対象マシンのユーザー領域に限られます。",
                plan, "セットアップ", "キャンセル");
            if (!proceed) return;
            _busy[machine.Id] = ("セットアップ", DateTime.UtcNow);
            RebuildList();
            var progress = new Progress<string>(_ => { });
            var result = await MachineOps.SetupFullAsync(machine, progress);
            _busy.Remove(machine.Id);
            _lastRemoteRefresh = DateTime.MinValue;
            await RefreshAsync();
            LogsWindow.Show(this, machine, result.Transcript.Count == 0
                ? new[] { result.Message }
                : result.Transcript.Concat(new[] { "", result.Message }).ToArray());
            if (!result.Ok) ConfirmWindow.Info(this, machine.DisplayName, result.Message);
            return;
        }

        _busy[machine.Id] = ("配置", DateTime.UtcNow);
        RebuildList();
        var (ok, message) = await MachineOps.DeployAsync(machine);
        _busy.Remove(machine.Id);
        _lastRemoteRefresh = DateTime.MinValue;
        await RefreshAsync();
        if (!ok) ConfirmWindow.Info(this, machine.DisplayName, message);
    }

    private static bool NodeIsSupported(string? version)
    {
        if (version is null) return false;
        var text = version.TrimStart('v', 'V').Split('.');
        if (text.Length < 2) return false;
        if (!int.TryParse(text[0], out var major)) return false;
        var minor = int.TryParse(text[1], out var parsed) ? parsed : 0;
        return major > 24 || (major == 24 && minor >= 9);
    }

    private async void SetupFull(Machine machine)
    {
        var plan = string.Join("\n", RemoteSetup.Plan(machine));
        var proceed = ConfirmWindow.Ask(this, $"{machine.DisplayName} に DSH をセットアップしますか",
            "Node 24.9 以上（無ければ導入）と dsh を導入し、操作ヘルパーを配置します。",
            plan, "セットアップ", "キャンセル");
        if (!proceed) return;
        _busy[machine.Id] = ("セットアップ", DateTime.UtcNow);
        RebuildList();
        var result = await MachineOps.SetupFullAsync(machine, new Progress<string>(_ => { }));
        _busy.Remove(machine.Id);
        _lastRemoteRefresh = DateTime.MinValue;
        await RefreshAsync();
        LogsWindow.Show(this, machine, result.Transcript.Count == 0
            ? new[] { result.Message }
            : result.Transcript.Concat(new[] { "", result.Message }).ToArray());
        if (!result.Ok) ConfirmWindow.Info(this, machine.DisplayName, result.Message);
    }

    private void Rename(Machine machine)
    {
        var name = RenameWindow.Ask(this, machine);
        if (string.IsNullOrWhiteSpace(name)) return;
        machine.Name = name.Trim();
        _config.Save(_configPath);
        RebuildList();
        Refreshed?.Invoke();
    }

    private void OpenUrl(Machine machine)
    {
        try { Process.Start(new ProcessStartInfo(machine.TargetUrl) { UseShellExecute = true }); }
        catch (Exception error) { ConfirmWindow.Info(this, machine.DisplayName, error.Message); }
    }

    /// <summary>Open the selected machine's DSH as its installed browser web app (PWA).</summary>
    private async void OpenPwa() => await OpenPwaAsync();

    private bool _pwaOpening;
    private bool _authOpening;

    /// <summary>
    /// Opens the PWA of the selected machine. The local DSH gets a browser session minted first;
    /// a remote DSH is opened in the app installed for the address it printed at startup, because
    /// its loopback address is on the other machine and cannot be opened from here.
    /// </summary>
    internal async Task OpenPwaAsync()
    {
        if (_pwaOpening) return;
        _pwaOpening = true;
        try
        {
            var machine = Selected();
            var (app, url) = await ResolvePwaAsync(machine);
            if (app is null)
            {
                ExplainMissingPwa(machine, url);
                return;
            }

            if (machine.Kind == MachineKind.Local)
            {
                var result = await PwaAuth.OpenAsync(machine, app);
                if (!result.Ok) ConfirmWindow.Info(this, "PWA を開く", result.Message);
            }
            else
            {
                var (ok, message) = BrowserApps.Launch(app);
                if (!ok) ConfirmWindow.Info(this, "PWA を開く", message);
            }
        }
        finally
        {
            _pwaOpening = false;
        }
    }

    /// <summary>The installed app for the machine and the address it was resolved from, or nulls.</summary>
    private static async Task<(BrowserAppInfo? App, string? Url)> ResolvePwaAsync(Machine machine)
    {
        if (machine.Kind == MachineKind.Local) return (BrowserApps.Find(machine), machine.TargetUrl);

        // hosts.json without a URL: the address the remote DSH printed at startup is the only one
        // this PC can open (Tailscale Serve, --public-url, ...). RemoteUrlsAsync drops loopback
        // addresses (they belong to the remote host) and the one-time token.
        var urls = await AuthUrls.RemoteUrlsAsync(machine);
        foreach (var url in urls)
        {
            var app = BrowserApps.FindForUrl(url, machine.Pwa);
            if (app is not null) return (app, url);
        }
        return (null, urls.FirstOrDefault());
    }

    /// <summary>Tell the user how to install the web app, and open the URL in the default browser.</summary>
    internal void ExplainMissingPwa(Machine machine, string? url)
    {
        if (BrowserApps.Installations().Count == 0)
        {
            ConfirmWindow.Info(this, "PWA を開く",
                "PWA に対応したブラウザが見つかりません。Chromium 系のブラウザをインストールし、DSH の画面から「アプリとしてインストール」で追加してください。");
            return;
        }

        var subject = machine.Kind == MachineKind.Local ? "このPCの DSH" : $"{machine.DisplayName} の DSH";
        if (string.IsNullOrWhiteSpace(url))
        {
            ConfirmWindow.Info(this, "PWA が見つかりません",
                machine.Kind == MachineKind.Local
                    ? "このPCの DSH の URL を確認できませんでした。"
                    : $"{subject} の URL を確認できませんでした。hosts.json の url か、起動ログの `dsh web: …` の行を確認してください。");
            return;
        }

        var proceed = ConfirmWindow.Ask(this, "PWA が見つかりません",
            $"{subject} はブラウザの PWA（アプリ）としてインストールされていません。お使いのブラウザでこの URL を開き、「アプリとしてインストール」（または「アプリをインストール」）で追加すると、ここから直接開けます。",
            url, "ブラウザで開く", "閉じる");
        if (!proceed) return;
        var (ok, message) = BrowserApps.OpenInBrowser(url);
        if (!ok) ConfirmWindow.Info(this, "PWA を開く", message);
    }

    private void OpenConfig()
    {
        _config.Save(_configPath);
        try { Process.Start(new ProcessStartInfo(LauncherConfig.DefaultPath) { UseShellExecute = true }); }
        catch (Exception error) { ConfirmWindow.Info(this, "設定", error.Message); }
    }

    /// <summary>Issues the `?token=` URL that authenticates a new browser against a running DSH.</summary>
    internal async Task IssueAuthUrlAsync(Machine machine)
    {
        if (_authOpening) return;
        _authOpening = true;
        try
        {
            AuthUrlInfo info;
            try
            {
                info = await AuthUrls.IssueAsync(machine);
            }
            catch (Exception error)
            {
                ConfirmWindow.Info(this, "新しいブラウザの認証 URL", error.Message);
                return;
            }
            if (!info.Ok)
            {
                ConfirmWindow.Info(this, "新しいブラウザの認証 URL", info.Message);
                return;
            }
            AuthUrlWindow.Show(this, machine, info);
        }
        finally
        {
            _authOpening = false;
        }
    }

    /// <summary>Tray (this PC only): the selected row is not part of the tray menu.</summary>
    internal void IssueLocalAuthUrl() => _ = IssueAuthUrlAsync(_config.LocalMachine);

    private void AddMachine()
    {
        var machine = AddMachineWindow.Ask(this);
        if (machine is null) return;
        _config.Machines.Add(machine);
        _config.Save(_configPath);
        _selectedId = machine.Id;
        BeginRefresh();
    }

    private async void ShowLogs(Machine machine)
    {
        var lines = await MachineOps.TailAsync(machine, 200);
        LogsWindow.Show(this, machine, lines);
    }

    private static void DarkTitleBar(Window window)
    {
        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            var value = 1;
            DwmSetWindowAttribute(handle, 20, ref value, sizeof(int));
        }
        catch
        {
            // Dark title bar is cosmetic.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

internal sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly MainWindow _window;
    private readonly WinForms.ToolStripMenuItem _header = new() { Enabled = false };

    public TrayIcon(MainWindow window)
    {
        _window = window;
        _icon = new WinForms.NotifyIcon
        {
            Icon = BuildIcon(),
            Text = "DSH Launcher",
            Visible = true,
            ContextMenuStrip = new WinForms.ContextMenuStrip(),
        };
        _icon.DoubleClick += (_, _) => ShowWindow();
        _icon.ContextMenuStrip.Opening += (_, _) => BuildMenu();
        _icon.BalloonTipClicked += (_, _) => _window.Dispatcher.Invoke(() => _window.InstallAvailableUpdate());
        window.Refreshed += BuildMenu;
        window.UpdateFound += ShowUpdateBalloon;
    }

    private string? _notifiedVersion;

    private void ShowUpdateBalloon(UpdateInfo info)
    {
        if (_notifiedVersion == info.Version) return;
        _notifiedVersion = info.Version;
        try
        {
            _icon.BalloonTipTitle = "DSH Launcher の更新";
            _icon.BalloonTipText = $"v{info.Version} が利用可能です。クリックするとダウンロードとインストールを行います。";
            _icon.BalloonTipIcon = WinForms.ToolTipIcon.Info;
            _icon.ShowBalloonTip(10000);
        }
        catch
        {
            // Desktop notifications are best-effort.
        }
    }

    private void ShowWindow()
    {
        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void BuildMenu()
    {
        var menu = _icon.ContextMenuStrip!;
        menu.Items.Clear();
        var machines = _window.Config.Machines;
        var statuses = machines.Select(m => (Machine: m, Status: _window.StatusOf(m))).ToList();
        var running = statuses.Count(x => x.Status.State == MachineState.Running);
        var attention = statuses.Count(x => x.Status.State is MachineState.NeedsSetup or MachineState.Unreachable);
        _header.Text = $"{machines.Count} 台中 {running} 台稼働 · {attention} 台要対応";
        menu.Items.Add(_header);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("PWA を開く", null, (_, _) => OpenPwa());
        menu.Items.Add("この PC の認証 URL…", null, (_, _) => _window.Dispatcher.Invoke(() => _window.IssueLocalAuthUrl()));
        menu.Items.Add(new WinForms.ToolStripSeparator());

        var pinned = statuses
            .Where(x => x.Status.State == MachineState.Running)
            .Concat(statuses.Where(x => x.Status.State != MachineState.Running))
            .Take(3)
            .ToList();
        foreach (var (machine, status) in pinned)
        {
            var item = new WinForms.ToolStripMenuItem($"{machine.DisplayName}   {status.StateText}")
            {
                ForeColor = status.State == MachineState.Running ? Drawing.Color.FromArgb(0x4c, 0xc3, 0x8a)
                    : status.State is MachineState.NeedsSetup or MachineState.Unreachable ? Drawing.Color.FromArgb(0xd9, 0xa4, 0x41)
                    : Drawing.Color.FromArgb(0xa1, 0xa1, 0xa6),
            };
            item.DropDownItems.Add("認証 URL を発行…", null, (_, _) =>
                _window.Dispatcher.Invoke(() => { _ = _window.IssueAuthUrlAsync(machine); }));
            item.DropDownItems.Add("ブラウザで開く", null, (_, _) => OpenUrl(machine));
            item.DropDownItems.Add("再起動", null, (_, _) => Run(machine, "restart"));
            item.DropDownItems.Add("停止", null, (_, _) => Run(machine, "stop"));
            item.DropDownItems.Add(new WinForms.ToolStripSeparator());
            item.DropDownItems.Add("ログを開く", null, (_, _) => ShowLogs(machine));
            item.DropDownItems.Add("詳細（一覧を開く）", null, (_, _) => ShowWindow());
            menu.Items.Add(item);
        }

        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("すべてのマシン…", null, (_, _) => ShowWindow());
        menu.Items.Add("稼働中をまとめて再起動…", null, (_, _) => RestartAll());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("ログ", null, (_, _) => ShowLogs(_window.Config.LocalMachine));
        menu.Items.Add("設定", null, (_, _) => Process.Start(new ProcessStartInfo(LauncherConfig.DefaultPath) { UseShellExecute = true }));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        var update = _window.AvailableUpdate;
        if (update is not null)
        {
            menu.Items.Add($"v{update.Version} に更新…", null, (_, _) =>
                _window.Dispatcher.Invoke(() => _window.InstallAvailableUpdate()));
        }
        menu.Items.Add("更新を確認…", null, (_, _) =>
            _window.Dispatcher.Invoke(() => _window.RequestUpdateCheck()));
        var dshUpdate = _window.AvailableDshUpdate;
        if (dshUpdate is not null)
        {
            menu.Items.Add($"DSH {dshUpdate} に更新…", null, (_, _) =>
                _window.Dispatcher.Invoke(() => _window.InstallAvailableDshUpdate()));
        }
        menu.Items.Add("DSH の更新を確認…", null, (_, _) =>
            _window.Dispatcher.Invoke(() => _window.RequestDshUpdateCheck()));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("終了", null, (_, _) => { _icon.Visible = false; Application.Current.Shutdown(); });
    }

    private void OpenUrl(Machine machine)
    {
        try { Process.Start(new ProcessStartInfo(machine.TargetUrl) { UseShellExecute = true }); }
        catch { /* opening the browser is best-effort */ }
    }

    private void OpenPwa()
    {
        _window.Dispatcher.Invoke(() => _ = _window.OpenPwaAsync());
    }

    private void ShowLogs(Machine machine)
    {
        var lines = MachineOps.TailAsync(machine, 200).GetAwaiter().GetResult();
        _window.Dispatcher.Invoke(() => LogsWindow.Show(_window, machine, lines));
    }

    private void Run(Machine machine, string verb)
    {
        var status = _window.StatusOf(machine);
        if (status.State == MachineState.Running)
        {
            var confirmed = _window.Dispatcher.Invoke(() => ConfirmWindow.Ask(_window,
                $"{machine.DisplayName} を{(verb == "restart" ? "再起動" : "停止")}しますか",
                verb == "restart"
                    ? "実行中のセッションは中断され、ページは再接続します。停止と起動で最大 90 秒かかります。"
                    : "実行中のセッションは中断されます。",
                MachineOps.DisplayCommand(machine, verb), verb == "restart" ? "再起動" : "停止"));
            if (!confirmed) return;
        }
        _ = _window.Dispatcher.Invoke(async () =>
        {
            await MachineOps.ActionAsync(machine, verb);
            await _window.RefreshAsync();
        });
    }

    private void RestartAll()
    {
        var running = _window.Config.Machines.Where(m => _window.StatusOf(m).State == MachineState.Running).ToList();
        if (running.Count == 0) return;
        var confirmed = _window.Dispatcher.Invoke(() => ConfirmWindow.Ask(_window,
            $"稼働中の {running.Count} 台を再起動しますか",
            "対象のセッションは中断され、ページは再接続します。",
            string.Join("\n", running.Select(m => MachineOps.DisplayCommand(m, "restart"))), "再起動"));
        if (!confirmed) return;
        _ = Task.Run(async () =>
        {
            foreach (var machine in running) await MachineOps.ActionAsync(machine, "restart");
            await _window.Dispatcher.InvokeAsync(async () => await _window.RefreshAsync());
        });
    }

    private static Drawing.Icon BuildIcon()
    {
        // Prefer the application icon compiled into the exe (app.ico) so the tray matches Explorer.
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var associated = Drawing.Icon.ExtractAssociatedIcon(path);
                if (associated is not null) return associated;
            }
        }
        catch
        {
            // Fall through to the drawn icon.
        }

        using var bitmap = new Drawing.Bitmap(32, 32);
        using (var graphics = Drawing.Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            graphics.Clear(Drawing.Color.Transparent);
            using var background = new Drawing.SolidBrush(Drawing.Color.FromArgb(0x23, 0x23, 0x25));
            graphics.FillRectangle(background, 1, 1, 30, 30);
            using var pen = new Drawing.Pen(Drawing.Color.FromArgb(0xed, 0xed, 0xed), 2);
            graphics.DrawRectangle(pen, 1, 1, 29, 29);
            using var font = new Drawing.Font("Consolas", 12, Drawing.FontStyle.Bold);
            using var text = new Drawing.SolidBrush(Drawing.Color.FromArgb(0xed, 0xed, 0xed));
            graphics.DrawString(">_", font, text, 2, 7);
            using var dot = new Drawing.SolidBrush(Drawing.Color.FromArgb(0x4c, 0xc3, 0x8a));
            graphics.FillEllipse(dot, 22, 22, 8, 8);
        }
        var handle = bitmap.GetHicon();
        return Drawing.Icon.FromHandle(handle);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}















