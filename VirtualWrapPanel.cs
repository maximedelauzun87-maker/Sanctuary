using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Grille virtualisée (taille de case fixe) : seules les jaquettes visibles, plus une ligne de marge, existent. Rend le mode grille du Big Picture fluide même avec des centaines de jeux.</summary>
public class VirtualWrapPanel : VirtualizingPanel, IScrollInfo
{
    public const double ItemW = 224, ItemH = 355;          // 190 × 285 de jaquette + marges et cadre de sélection
    /// <summary>Premier et dernier index générés (pour charger les jaquettes visibles).</summary>
    public static event Action<int, int> RangeChanged;

    Size extent, viewport; Point offset; ScrollViewer owner;
    static int Cols(double w) => Math.Max(1, (int)(w / ItemW));

    protected override Size MeasureOverride(Size avail)
    {
        _ = InternalChildren;          // crée le générateur de conteneurs
        var itemsOwner = ItemsControl.GetItemsOwner(this);
        int n = itemsOwner?.Items.Count ?? 0;
        double w = double.IsInfinity(avail.Width) ? 1280 : avail.Width, h = double.IsInfinity(avail.Height) ? 720 : avail.Height;
        int cols = Cols(w), rows = (n + cols - 1) / cols;
        var ne = new Size(w, rows * ItemH); var nv = new Size(w, h);
        bool changed = ne != extent || nv != viewport;
        extent = ne; viewport = nv;
        offset.Y = Math.Clamp(offset.Y, 0, Math.Max(0, extent.Height - viewport.Height));
        if (changed) owner?.InvalidateScrollInfo();
        if (n == 0) { RemoveAllChildren(); return new Size(w, h); }
        int firstRow = (int)(offset.Y / ItemH), lastRow = (int)((offset.Y + h) / ItemH);
        int first = Math.Max(0, (firstRow - 1) * cols), last = Math.Min(n - 1, (lastRow + 2) * cols - 1);
        Realize(first, last);
        RangeChanged?.Invoke(first, last);
        return new Size(w, h);
    }

    void Realize(int first, int last)
    {
        IItemContainerGenerator gen = ItemContainerGenerator;
        var pos = gen.GeneratorPositionFromIndex(first);
        int childIndex = pos.Offset == 0 ? pos.Index : pos.Index + 1;
        using (gen.StartAt(pos, GeneratorDirection.Forward, true))
        {
            for (int i = first; i <= last; i++, childIndex++)
            {
                var child = gen.GenerateNext(out bool isNew) as UIElement;
                if (child == null) break;
                if (isNew)
                {
                    if (childIndex >= InternalChildren.Count) AddInternalChild(child); else InsertInternalChild(childIndex, child);
                    gen.PrepareItemContainer(child);
                }
                child.Measure(new Size(ItemW, ItemH));
            }
        }
        // les cases sorties de l'écran sont libérées
        for (int i = InternalChildren.Count - 1; i >= 0; i--)
        {
            int idx = gen.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (idx < first || idx > last) { gen.Remove(new GeneratorPosition(i, 0), 1); RemoveInternalChildRange(i, 1); }
        }
    }

    void RemoveAllChildren()
    {
        if (InternalChildren.Count == 0) return;
        ((IItemContainerGenerator)ItemContainerGenerator).RemoveAll();
        InternalChildren.Clear();
    }

    protected override Size ArrangeOverride(Size final)
    {
        IItemContainerGenerator gen = ItemContainerGenerator;
        int cols = Cols(final.Width);
        double x0 = Math.Max(0, (final.Width - cols * ItemW) / 2);
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int idx = gen.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (idx < 0) continue;
            InternalChildren[i].Arrange(new Rect(x0 + (idx % cols) * ItemW, (idx / cols) * ItemH - offset.Y, ItemW, ItemH));
        }
        return final;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Remove:
            case NotifyCollectionChangedAction.Replace:
                RemoveInternalChildRange(args.Position.Index, args.ItemUICount); break;
            case NotifyCollectionChangedAction.Move:
                RemoveInternalChildRange(args.OldPosition.Index, args.ItemUICount); break;
            case NotifyCollectionChangedAction.Reset:
                InternalChildren.Clear(); offset.Y = 0; break;
        }
        InvalidateMeasure();
    }

    protected override void BringIndexIntoView(int index)
    {
        int cols = Cols(viewport.Width > 0 ? viewport.Width : 1280);
        ScrollRowIntoView(index / cols);
    }

    void ScrollRowIntoView(int row)
    {
        double top = row * ItemH;
        if (top < offset.Y) SetVerticalOffset(top);
        else if (top + ItemH > offset.Y + viewport.Height) SetVerticalOffset(top + ItemH - viewport.Height);
    }

    // ---- IScrollInfo
    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; } = true;
    public double ExtentWidth => extent.Width;
    public double ExtentHeight => extent.Height;
    public double ViewportWidth => viewport.Width;
    public double ViewportHeight => viewport.Height;
    public double HorizontalOffset => 0;
    public double VerticalOffset => offset.Y;
    public ScrollViewer ScrollOwner { get => owner; set => owner = value; }
    public void LineUp() => SetVerticalOffset(offset.Y - 60);
    public void LineDown() => SetVerticalOffset(offset.Y + 60);
    public void LineLeft() { }
    public void LineRight() { }
    public void MouseWheelUp() => SetVerticalOffset(offset.Y - 120);
    public void MouseWheelDown() => SetVerticalOffset(offset.Y + 120);
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
    public void PageUp() => SetVerticalOffset(offset.Y - viewport.Height);
    public void PageDown() => SetVerticalOffset(offset.Y + viewport.Height);
    public void PageLeft() { }
    public void PageRight() { }
    public void SetHorizontalOffset(double o) { }
    public void SetVerticalOffset(double o)
    {
        o = Math.Clamp(o, 0, Math.Max(0, extent.Height - viewport.Height));
        if (Math.Abs(o - offset.Y) < 0.5) return;
        offset.Y = o; owner?.InvalidateScrollInfo(); InvalidateMeasure();
    }
    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var c = InternalChildren[i];
            if (c != visual && !c.IsAncestorOf(visual)) continue;
            int idx = ((IItemContainerGenerator)ItemContainerGenerator).IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (idx >= 0) ScrollRowIntoView(idx / Cols(viewport.Width > 0 ? viewport.Width : 1280));
            break;
        }
        return rectangle;
    }
}
