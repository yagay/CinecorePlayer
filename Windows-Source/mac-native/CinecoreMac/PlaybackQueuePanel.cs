using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace CinecoreMac;

internal sealed class PlaybackQueuePanel : Grid
{
    internal sealed record Row(string Title, bool IsCurrent, Action? Play);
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
        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*") };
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
        _count = new TextBlock { Foreground = Secondary, Margin = new Thickness(4, 0, 0, 4), FontSize = 11 };
        Grid.SetRow(_count, 2);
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
                Content = label, HorizontalAlignment = HorizontalAlignment.Stretch,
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
        Grid.SetRow(_list, 3);
        body.Children.Add(_list);
        _search.TextChanged += (_, _) => Refresh(false);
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

    public void Open(IReadOnlyList<Row> rows)
    {
        _rows = rows;
        _search.Text = "";
        IsVisible = true;
        Refresh(true);
        _list.Focus();
    }

    public void Dismiss()
    {
        if (!IsVisible) return;
        IsVisible = false;
        _rows = Array.Empty<Row>();
        _list.ItemsSource = _rows;
        Dismissed?.Invoke();
    }

    private void Refresh(bool jumpToCurrent)
    {
        if (!IsVisible) return;
        string term = (_search.Text ?? "").Trim();
        var matches = term.Length == 0 ? _rows.ToArray() :
            _rows.Where(r => r.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase)).ToArray();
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
