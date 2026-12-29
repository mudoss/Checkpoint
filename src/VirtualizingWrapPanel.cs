using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Checkpoint;

// Eşit boyutlu kartlar için sanallaştırmalı sarma paneli: kütüphane ne kadar büyürse büyüsün
// yalnızca görünen satırlar (üstte ve altta birer yedek satırla) oluşturulur, kartlar geri dönüştürülür.
public sealed class VirtualizingWrapPanel : VirtualizingPanel, IScrollInfo
{
    private Size _item;          // bir kartın dış boşluk dahil boyutu (tüm kartlarda aynı)
    private Size _extent;
    private Size _viewport;
    private double _offset;
    private int _columns = 1;
    private int _first, _last = -1;

    public VirtualizingWrapPanel() => ClipToBounds = true;

    private int ItemCount => ItemsControl.GetItemsOwner(this)?.Items.Count ?? 0;
    private double CellWidth => Math.Max(96, _item.Width);
    private double CellHeight => Math.Max(100, _item.Height);

    private (int First, int Last) Range(int count, double offset)
    {
        var firstRow = Math.Max(0, (int)(offset / CellHeight) - 1);
        var endRow = (int)Math.Ceiling((offset + _viewport.Height) / CellHeight) + 1;
        return (Math.Min(count - 1, firstRow * _columns), Math.Min(count - 1, endRow * _columns - 1));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = InternalChildren; // üretici ancak buna erişildikten sonra hazır olur
        var count = ItemCount;
        var width = double.IsInfinity(availableSize.Width) ? 800 : availableSize.Width;
        var height = double.IsInfinity(availableSize.Height) ? 600 : availableSize.Height;
        var viewport = new Size(width, height);
        var generator = (IRecyclingItemContainerGenerator)ItemContainerGenerator;

        if (count == 0)
        {
            if (children.Count > 0) { generator.RemoveAll(); RemoveInternalChildRange(0, children.Count); }
            _first = 0; _last = -1; _offset = 0;
            UpdateScrollInfo(new Size(width, 0), viewport);
            return viewport;
        }

        _viewport = viewport;
        // Kart boyutu ilk ölçümde bilinmez ya da kart boyutu ayarıyla değişebilir: oturana kadar yinele.
        for (var pass = 0; pass < 3; pass++)
        {
            var known = _item.Width > 0;
            _columns = known ? Math.Max(1, (int)(width / CellWidth)) : 1;
            var rows = (count + _columns - 1) / _columns;
            _offset = known ? Math.Clamp(_offset, 0, Math.Max(0, rows * CellHeight - height)) : _offset;
            var (first, last) = known ? Range(count, _offset) : (0, 0);
            var size = Realize(generator, first, last);
            var same = Math.Abs(size.Width - _item.Width) < 0.5 && Math.Abs(size.Height - _item.Height) < 0.5;
            _item = size;
            _first = first; _last = last;
            if (same) break;
        }

        _columns = Math.Max(1, (int)(width / CellWidth));
        var total = (count + _columns - 1) / _columns * CellHeight;
        UpdateScrollInfo(new Size(width, total), viewport);
        return viewport;
    }

    private Size Realize(IRecyclingItemContainerGenerator generator, int first, int last)
    {
        var children = InternalChildren;

        // Aralık dışındakileri geri dönüşüme gönder; klavye/oyun kolu odağındaki kart kalır.
        for (var i = children.Count - 1; i >= 0; i--)
        {
            var position = new GeneratorPosition(i, 0);
            var index = generator.IndexFromGeneratorPosition(position);
            if ((index >= first && index <= last) || children[i].IsKeyboardFocusWithin) continue;
            generator.Recycle(position, 1);
            RemoveInternalChildRange(i, 1);
        }

        var size = _item;
        var start = generator.GeneratorPositionFromIndex(first);
        var childIndex = start.Offset == 0 ? start.Index : start.Index + 1;
        using (generator.StartAt(start, GeneratorDirection.Forward, true))
        {
            for (var index = first; index <= last; index++, childIndex++)
            {
                if (generator.GenerateNext(out var isNew) is not UIElement child) break;
                if (isNew || childIndex >= children.Count || !ReferenceEquals(children[childIndex], child))
                {
                    if (childIndex >= children.Count) AddInternalChild(child);
                    else InsertInternalChild(childIndex, child);
                    generator.PrepareItemContainer(child);
                }
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                if (index == first) size = child.DesiredSize;
            }
        }
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = InternalChildren;
        for (var i = 0; i < children.Count; i++)
        {
            var index = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (index >= 0) children[i].Arrange(Cell(index));
        }
        return finalSize;
    }

    private Rect Cell(int index) => new(index % _columns * CellWidth, index / _columns * CellHeight - _offset,
        CellWidth, CellHeight);

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Remove:
            case NotifyCollectionChangedAction.Replace:
                if (args.ItemUICount > 0) RemoveInternalChildRange(args.Position.Index, args.ItemUICount);
                break;
            case NotifyCollectionChangedAction.Move:
                if (args.ItemUICount > 0) RemoveInternalChildRange(args.OldPosition.Index, args.ItemUICount);
                break;
            case NotifyCollectionChangedAction.Reset:
                _item = default; // görünüm (dikey/yatay) değişmiş olabilir
                break;
        }
        base.OnItemsChanged(sender, args);
    }

    protected override void BringIndexIntoView(int index)
    {
        if (index < 0 || index >= ItemCount) return;
        ShowRow(index / _columns * CellHeight);
        UpdateLayout();
    }

    private void ShowRow(double top)
    {
        if (top < _offset) SetVerticalOffset(top);
        else if (top + CellHeight > _offset + _viewport.Height) SetVerticalOffset(top + CellHeight - _viewport.Height);
    }

    private void UpdateScrollInfo(Size extent, Size viewport)
    {
        _extent = extent;
        _viewport = viewport;
        _offset = Math.Clamp(_offset, 0, Math.Max(0, extent.Height - viewport.Height));
        ScrollOwner?.InvalidateScrollInfo();
    }

    public ScrollViewer? ScrollOwner { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public bool CanHorizontallyScroll { get; set; }
    public double ExtentWidth => _extent.Width;
    public double ExtentHeight => _extent.Height;
    public double ViewportWidth => _viewport.Width;
    public double ViewportHeight => _viewport.Height;
    public double HorizontalOffset => 0;
    public double VerticalOffset => _offset;

    public void SetHorizontalOffset(double offset) { }

    public void SetVerticalOffset(double offset)
    {
        offset = Math.Clamp(offset, 0, Math.Max(0, _extent.Height - _viewport.Height));
        if (offset == _offset) return;
        _offset = offset;
        // Görünen satır aralığı değişmediyse yalnızca yerleştir; kart üretmeye gerek yok.
        var range = Range(ItemCount, offset);
        if (range.First != _first || range.Last != _last) InvalidateMeasure();
        else InvalidateArrange();
        ScrollOwner?.InvalidateScrollInfo();
    }

    public void LineUp() => SetVerticalOffset(_offset - 48);
    public void LineDown() => SetVerticalOffset(_offset + 48);
    public void PageUp() => SetVerticalOffset(_offset - _viewport.Height);
    public void PageDown() => SetVerticalOffset(_offset + _viewport.Height);
    public void MouseWheelUp() => SetVerticalOffset(_offset - 144);
    public void MouseWheelDown() => SetVerticalOffset(_offset + 144);
    public void LineLeft() { }
    public void LineRight() { }
    public void PageLeft() { }
    public void PageRight() { }
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        DependencyObject? current = visual;
        while (current != null && VisualTreeHelper.GetParent(current) != this)
            current = VisualTreeHelper.GetParent(current);
        if (current is not UIElement child) return rectangle;
        var index = ItemContainerGenerator.IndexFromGeneratorPosition(
            new GeneratorPosition(InternalChildren.IndexOf(child), 0));
        if (index < 0) return rectangle;
        ShowRow(index / _columns * CellHeight);
        return Cell(index);
    }
}
