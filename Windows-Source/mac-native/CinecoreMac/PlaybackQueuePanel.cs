using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace CinecoreMac;

internal sealed class PlaybackQueuePanel : Grid
{
    internal sealed record Row(string Title, bool IsCurrent, Action? Play,
        string? Path = null, DateTime Modified = default, long Bytes = 0, double Duration = 0, int Height = 0,
        double Position = 0, int Width = 0, Func<(double Position, double Duration, int Width, int Height)>? Live = null);
    private static readonly (string Key, string Label)[] SortModes =
    {
        ("original", "Ordine originale"), ("title", "Nome"), ("date", "Data di modifica"),
        ("size", "Dimensione file"), ("duration", "Durata"), ("resolution", "Risoluzione")
    };
    private readonly ComboBox _sort;
    private readonly Button _direction;
    private readonly CheckBox _preview;
    private readonly CheckBox _autoScan;
    private TextBlock _scanStatus = new();
    private CancellationTokenSource? _scanRequest;
    private bool _descending = MacSettings.Get("playbackQueueDescending", false);
    public event Action? Dismissed;

    private static readonly IBrush PanelFill = new SolidColorBrush(Color.FromRgb(20, 25, 33));
    private static readonly IBrush Edge = new SolidColorBrush(Color.FromRgb(67, 76, 90));
    private static readonly IBrush Highlight = new SolidColorBrush(Color.FromRgb(31, 62, 96));
    private static readonly IBrush Secondary = new SolidColorBrush(Color.FromRgb(169, 189, 214));
    private readonly ListBox _list;
    private readonly TextBox _search;
    private readonly Border _panel;
    private readonly TextBlock _count;
    private IReadOnlyList<Row> _rows = Array.Empty<Row>();

    public PlaybackQueuePanel()
    {
        IsVisible = false;
        Background = Brushes.Transparent;
        _panel = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(12, 48, 12, 60),
            Width = 360, Padding = new Thickness(12),
            Background = PanelFill, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12)
        };
        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,*") };
        _panel.Child = body;
        Children.Add(_panel);
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(4, 0, 2, 8) };
        bar.Children.Add(new TextBlock
        {
            Text = L10n.T("Coda"), Foreground = Brushes.White, FontSize = 17, FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        var close = new Button { Content = "×", FontSize = 19, Padding = new Thickness(10, 3), Foreground = Brushes.White, Background = Brushes.Transparent };
        ToolTip.SetTip(close, L10n.T("Chiudi"));
        close.Click += (_, _) => Dismiss();
        Grid.SetColumn(close, 1);
        bar.Children.Add(close);
        body.Children.Add(bar);

        _search = new TextBox { Watermark = L10n.T("Cerca nella coda"), Margin = new Thickness(0, 0, 0, 7) };
        Grid.SetRow(_search, 1);
        body.Children.Add(_search);
        var tools = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 0, 0, 7)
        };
        _sort = new ComboBox
        {
            ItemsSource = SortModes.Select(mode => L10n.T(mode.Label)).ToArray(),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = Math.Max(0, Array.FindIndex(SortModes, mode => mode.Key == MacSettings.Get("playbackQueueSort", "original")))
        };
        ToolTip.SetTip(_sort, L10n.T("Ordina per"));
        _direction = new Button { Padding = new Thickness(8, 3), Margin = new Thickness(5, 0), VerticalAlignment = VerticalAlignment.Stretch };
        SetDirectionLabel();
        _preview = new CheckBox { Content = L10n.T("Miniature coda"), IsChecked = MacSettings.Get("playbackQueueThumbnails", false) };
        Grid.SetColumn(_direction, 1);
        Grid.SetColumn(_preview, 2);
        tools.Children.Add(_sort);
        tools.Children.Add(_direction);
        tools.Children.Add(_preview);
        Grid.SetRow(tools, 2);
        body.Children.Add(tools);

        var scanBar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 5) };
        _autoScan = new CheckBox { Content = L10n.T("Scansione automatica video"), IsChecked = MacSettings.Get("playbackQueueAutoScan", true) };
        _scanStatus = new TextBlock { Foreground = Secondary, FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(5, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(_scanStatus, 1);
        scanBar.Children.Add(_autoScan);
        scanBar.Children.Add(_scanStatus);
        Grid.SetRow(scanBar, 3);
        body.Children.Add(scanBar);

        _count = new TextBlock { Foreground = Secondary, Margin = new Thickness(4, 0, 0, 4), FontSize = 11 };
        Grid.SetRow(_count, 4);
        body.Children.Add(_count);
        _list = new ListBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0) };
        _list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        _list.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        _list.ItemTemplate = new FuncDataTemplate<Row>((row, _) =>
        {
            if (row == null) return new TextBlock();
            var label = new TextBlock
            {
                Text = row.IsCurrent ? "▶  " + row.Title : row.Title,
                Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = row.IsCurrent ? FontWeight.SemiBold : FontWeight.Normal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var button = new Button
            {
                Content = BuildRowContent(row, label, _preview.IsChecked == true), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 32,
                Padding = new Thickness(8, 3), Background = row.IsCurrent ? Highlight : Brushes.Transparent
            };
            ToolTip.SetTip(button, row.Title);
            button.Click += (_, _) =>
            {
                if (row.Play is not { } play) return;
                Dismiss();
                play();
            };
            return button;
        });
        Grid.SetRow(_list, 5);
        body.Children.Add(_list);
        _search.TextChanged += (_, _) => Refresh(false);
        _sort.SelectionChanged += (_, _) =>
        {
            if (_sort.SelectedIndex < 0) return;
            MacSettings.Set("playbackQueueSort", SortModes[_sort.SelectedIndex].Key);
            Refresh(true);
        };
        _direction.Click += (_, _) =>
        {
            _descending = !_descending;
            MacSettings.Set("playbackQueueDescending", _descending);
            SetDirectionLabel();
            Refresh(true);
        };
        _autoScan.Click += (_, _) =>
        {
            MacSettings.Set("playbackQueueAutoScan", _autoScan.IsChecked == true);
            StartAutoScan();
        };
        _preview.Click += (_, _) =>
        {
            MacSettings.Set("playbackQueueThumbnails", _preview.IsChecked == true);
            Refresh(true);
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            Dismiss();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        PointerPressed += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, this)) return;
            Dismiss();
            e.Handled = true;
        };
        SizeChanged += (_, _) => _panel.Width = Math.Clamp(Bounds.Width - 24, 120, 360);
    }

    private void SetDirectionLabel()
    {
        _direction.Content = _descending ? "↓" : "↑";
        ToolTip.SetTip(_direction, L10n.T(_descending ? "Ordine decrescente" : "Ordine crescente"));
    }

    private static Control BuildRowContent(Row row, TextBlock label, bool showPreview)
    {
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions(showPreview ? "78,*" : "0,*") };
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var timing = new TextBlock { Foreground = Secondary, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        var progress = new ProgressBar { Height = 3, Minimum = 0, Maximum = 1, IsHitTestVisible = false };
        text.Children.Add(label);
        text.Children.Add(timing);
        text.Children.Add(progress);
        Grid.SetColumn(text, 1);
        line.Children.Add(text);
        var image = new Image { Width = 74, Height = 42, Stretch = Stretch.Uniform };
        var holder = new Border
        {
            Width = 74, Height = 42, HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromRgb(12, 15, 21)), CornerRadius = new CornerRadius(4),
            ClipToBounds = true, Child = image
        };
        if (showPreview)
        {
            if (row.Path == null) ToolTip.SetTip(holder, L10n.T("Miniatura non disponibile"));
            line.Children.Add(holder);
        }
        QueueMediaDetails? details = PlaybackQueueThumbnail.CachedDetails(row.Path, row.Modified);
        void UpdateText()
        {
            var live = row.Live?.Invoke();
            double seconds = live?.Duration > 0 ? live.Value.Duration : row.Duration > 0 ? row.Duration : details?.Duration ?? 0;
            double elapsed = live?.Position ?? row.Position;
            int h = live?.Height > 0 ? live.Value.Height : details?.Height > 0 ? details.Height : row.Height;
            int w = live?.Width > 0 ? live.Value.Width : details?.Width > 0 ? details.Width : row.Width;
            string pixels = h <= 0 ? "" : w > 0 ? $"  ·  {w}×{h}" : $"  ·  {h}p";
            timing.Text = (elapsed > 0 || seconds > 0 ? TimeLabel(elapsed) : "—") + " / " + (seconds > 0 ? TimeLabel(seconds) : "—") + pixels;
            progress.IsVisible = seconds > 0 && elapsed > 0;
            progress.Value = progress.IsVisible ? Math.Clamp(elapsed / seconds, 0, 1) : 0;
        }
        UpdateText();
        DispatcherTimer? timer = null;
        CancellationTokenSource? pending = null;
        line.AttachedToVisualTree += async (_, _) =>
        {
            if (row.Live != null || row.Path != null)
            {
                UpdateText();
                timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(800), DispatcherPriority.Background, (_, _) =>
                {
                    details = PlaybackQueueThumbnail.CachedDetails(row.Path, row.Modified) ?? details;
                    UpdateText();
                });
                timer.Start();
            }
            if (pending != null || row.Path == null) return;
            using var request = new CancellationTokenSource();
            pending = request;
            try
            {
                if (details == null && (row.Duration <= 0 || row.Width <= 0 || row.Height <= 0))
                {
                    details = await PlaybackQueueThumbnail.GetDetailsAsync(row.Path, row.Modified, request.Token, LibraryMediaScanner.IncludeNetworkFolders);
                    if (!request.IsCancellationRequested) UpdateText();
                }
                if (!showPreview || request.IsCancellationRequested) return;
                var bytes = await PlaybackQueueThumbnail.GetAsync(row.Path, row.Modified,
                    row.Duration > 0 ? row.Duration : details?.Duration ?? 0, request.Token, LibraryMediaScanner.IncludeNetworkFolders);
                if (request.IsCancellationRequested) return;
                if (bytes == null)
                {
                    ToolTip.SetTip(holder, L10n.T("Miniatura non disponibile"));
                    return;
                }
                using var stream = new MemoryStream(bytes);
                image.Source = new Bitmap(stream);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Console.Error.WriteLine("[queue thumbnail] " + ex.GetType().Name); }
            finally { if (ReferenceEquals(pending, request)) pending = null; }
        };
        line.DetachedFromVisualTree += (_, _) =>
        {
            timer?.Stop();
            var request = pending;
            pending = null;
            request?.Cancel();
            var bitmap = image.Source as Bitmap;
            image.Source = null;
            bitmap?.Dispose();
        };
        return line;
    }

    private static string TimeLabel(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > TimeSpan.MaxValue.TotalSeconds) return "—";
        var time = TimeSpan.FromSeconds(seconds);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
    }

    public void Open(IReadOnlyList<Row> rows)
    {
        _rows = rows;
        _search.Text = "";
        IsVisible = true;
        Refresh(true);
        _list.Focus();
        StartAutoScan();
    }

    private void StartAutoScan()
    {
        _scanRequest?.Cancel();
        _scanRequest = null;
        _scanStatus.Text = "";
        if (!IsVisible || _autoScan.IsChecked != true) return;
        var files = _rows.Where(row => PlaybackQueueThumbnail.CanScan(row.Path, LibraryMediaScanner.IncludeNetworkFolders) &&
            (row.Duration <= 0 || row.Height <= 0 || row.Width <= 0))
            .DistinctBy(row => row.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0) return;
        var request = new CancellationTokenSource();
        _scanRequest = request;
        _scanStatus.Text = $"0 / {files.Length}";
        _ = Task.Run(async () =>
        {
            int inspected = 0, found = 0;
            try
            {
                foreach (var row in files)
                {
                    request.Token.ThrowIfCancellationRequested();
                    try
                    {
                        if (await PlaybackQueueThumbnail.GetDetailsAsync(row.Path, row.Modified, request.Token, LibraryMediaScanner.IncludeNetworkFolders).ConfigureAwait(false) != null)
                            found++;
                    }
                    catch (OperationCanceledException) when (request.IsCancellationRequested) { break; }
                    catch (Exception ex) { Console.Error.WriteLine("[queue scan] " + ex.GetType().Name); }
                    inspected++;
                    if (inspected % 4 == 0 || inspected == files.Length)
                    {
                        int checkedCount = inspected;
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (ReferenceEquals(_scanRequest, request))
                                _scanStatus.Text = $"{checkedCount} / {files.Length}";
                        }, DispatcherPriority.Background);
                    }
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            finally
            {
                PlaybackQueueThumbnail.FlushMediaInfo();
                Console.Error.WriteLine($"[queue scan] read={inspected} cached_or_read={found} total={files.Length}");
                Dispatcher.UIThread.Post(() =>
                {
                    if (ReferenceEquals(_scanRequest, request))
                    {
                        _scanStatus.Text = $"{found} / {files.Length}";
                        _scanRequest = null;
                        string mode = SortModes[Math.Max(0, _sort.SelectedIndex)].Key;
                        if (found > 0 && mode is ("duration" or "resolution")) Refresh(false);
                    }
                    request.Dispose();
                }, DispatcherPriority.Background);
            }
        });
    }

    public void Dismiss()
    {
        if (!IsVisible) return;
        IsVisible = false;
        _scanRequest?.Cancel();
        _scanRequest = null;
        _ = Task.Run(PlaybackQueueThumbnail.FlushMediaInfo);
        _rows = Array.Empty<Row>();
        _list.ItemsSource = _rows;
        Dismissed?.Invoke();
    }

    private void Refresh(bool jumpToCurrent)
    {
        if (!IsVisible) return;
        string term = (_search.Text ?? "").Trim();
        var filtered = term.Length == 0 ? _rows :
            _rows.Where(r => r.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase));
        string mode = SortModes[Math.Max(0, _sort.SelectedIndex)].Key;
        var matches = PlaybackQueueOrder.Sort(filtered, mode, _descending, row => row.Title, (row, key) => key switch
        {
            "date" => row.Modified.Ticks,
            "size" => row.Bytes,
            "duration" => row.Duration > 0 ? row.Duration : PlaybackQueueThumbnail.CachedDetails(row.Path, row.Modified)?.Duration ?? 0,
            "resolution" => row.Height > 0 ? row.Height : PlaybackQueueThumbnail.CachedDetails(row.Path, row.Modified)?.Height ?? 0,
            _ => 0
        });
        _list.ItemsSource = matches;
        _count.Text = term.Length == 0 ? matches.Length.ToString() : $"{matches.Length} / {_rows.Count}";
        if (!jumpToCurrent) return;
        int index = Array.FindIndex(matches, r => r.IsCurrent);
        if (index < 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible && ReferenceEquals(_list.ItemsSource, matches)) _list.ScrollIntoView(index);
        }, DispatcherPriority.Loaded);
    }
}
