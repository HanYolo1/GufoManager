using System.Windows;
using System.Windows.Controls;

namespace GufoManager.App.Services;

/// <summary>
/// 0.59.2: a line of text (usually a CheckBox) with its ⓘ button right after it. A WrapPanel moved the ⓘ onto a line
/// of its own when the text was long; this one gives the text the width left after the ⓘ, so the text wraps
/// instead and the ⓘ stays beside its first line.
/// </summary>
public sealed class InfoAfter : Panel
{
    protected override Size MeasureOverride(Size available)
    {
        if (InternalChildren.Count < 2) return Measure(0, available);
        var info = InternalChildren[1];
        info.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = info.DesiredSize.Width;
        var first = InternalChildren[0];
        first.Measure(new Size(Math.Max(0, available.Width - w), available.Height));
        return new Size(first.DesiredSize.Width + w, Math.Max(first.DesiredSize.Height, info.DesiredSize.Height));
    }

    private Size Measure(int i, Size available)
    {
        if (InternalChildren.Count <= i) return default;
        InternalChildren[i].Measure(available);
        return InternalChildren[i].DesiredSize;
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (InternalChildren.Count == 0) return final;
        var first = InternalChildren[0];
        first.Arrange(new Rect(0, 0, first.DesiredSize.Width, final.Height));
        if (InternalChildren.Count > 1)
        {
            var info = InternalChildren[1];
            // Beside the first line (a CheckBox's first line sits in its top 32 px).
            info.Arrange(new Rect(first.DesiredSize.Width, 0, info.DesiredSize.Width, Math.Min(final.Height, 32)));
        }
        return final;
    }
}
