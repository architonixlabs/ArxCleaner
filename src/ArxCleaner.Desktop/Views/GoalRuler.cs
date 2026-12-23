using System.Globalization;
using ArxCleaner.Core;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;

namespace ArxCleaner.Desktop.Views;

/// <summary>
/// Shows the goal as a measured length, with each proposed item laid along it and any gap left hatched.
/// The item list and figures beside it carry the same information as text.
/// </summary>
public sealed class GoalRuler : Control
{
    public static readonly StyledProperty<Proposal?> ProposalProperty = AvaloniaProperty.Register<GoalRuler, Proposal?>(nameof(Proposal));
    public static readonly StyledProperty<long> RequiredProperty = AvaloniaProperty.Register<GoalRuler, long>(nameof(Required));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<GoalRuler, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> OnFillProperty = AvaloniaProperty.Register<GoalRuler, IBrush?>(nameof(OnFill));
    public static readonly StyledProperty<IBrush?> GapProperty = AvaloniaProperty.Register<GoalRuler, IBrush?>(nameof(Gap));
    public static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<GoalRuler, IBrush?>(nameof(Ink));

    private const double BarHeight = 46, Spacing = 3, TickHeight = 9;

    static GoalRuler() => AffectsRender<GoalRuler>(ProposalProperty, RequiredProperty, FillProperty, OnFillProperty, GapProperty, InkProperty);

    public Proposal? Proposal { get => GetValue(ProposalProperty); set => SetValue(ProposalProperty, value); }
    public long Required { get => GetValue(RequiredProperty); set => SetValue(RequiredProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? OnFill { get => GetValue(OnFillProperty); set => SetValue(OnFillProperty, value); }
    public IBrush? Gap { get => GetValue(GapProperty); set => SetValue(GapProperty, value); }
    public IBrush? Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, BarHeight + TickHeight + 22);

    protected override AutomationPeer OnCreateAutomationPeer() => new RulerPeer(this);

    public override void Render(DrawingContext context)
    {
        if (Proposal is not { } proposal || Required <= 0) return;
        var scale = Bounds.Width / Math.Max(Required, proposal.PotentialBytes);
        var x = 0.0;
        foreach (var item in proposal.Items)
        {
            var width = item.PotentialBytes * scale;
            var block = new Rect(x, 0, Math.Max(1, width - Spacing), BarHeight);
            context.DrawRectangle(Fill, null, block, 3, 3);
            DrawLabel(context, ByteSize.Format(item.PotentialBytes), OnFill, block);
            x += width;
        }

        if (proposal.ShortfallBytes > 0)
        {
            var gap = new Rect(x + 0.75, 0.75, Math.Max(1, proposal.ShortfallBytes * scale - 1.5), BarHeight - 1.5);
            var pen = new Pen(Gap, 1.5);
            var hatch = new Pen(Gap, 1);
            using (context.PushClip(gap))
                for (var i = gap.Left - BarHeight; i < gap.Right; i += 9) context.DrawLine(hatch, new Point(i, gap.Bottom), new Point(i + BarHeight, gap.Top));
            context.DrawRectangle(null, pen, gap, 3, 3);
            var size = ByteSize.Format(proposal.ShortfallBytes);
            if (!DrawLabel(context, size + " missing", Gap, gap, halo: true)) DrawLabel(context, size, Gap, gap, halo: true);
        }

        // The goal itself, marked under the bar like a dimension line.
        var end = Math.Min(Bounds.Width, Required * scale) - 0.5;
        var ink = new Pen(Ink, 1);
        var y = BarHeight + TickHeight - 2;
        context.DrawLine(ink, new Point(0.5, BarHeight + 3), new Point(0.5, y + 4));
        context.DrawLine(ink, new Point(end, BarHeight + 3), new Point(end, y + 4));
        context.DrawLine(ink, new Point(0.5, y), new Point(end, y));
        var goal = Text(ByteSize.Format(Required) + " needed", Ink, 12);
        context.DrawText(goal, new Point(Math.Max(0, end - goal.Width), y + 4));
    }

    private bool DrawLabel(DrawingContext context, string text, IBrush? brush, Rect area, bool halo = false)
    {
        var label = Text(text, brush, 14, FontWeight.SemiBold);
        if (label.Width + 12 > area.Width) return false;
        var origin = new Point(area.Center.X - label.Width / 2, area.Center.Y - label.Height / 2);
        if (halo) context.FillRectangle(this.TryFindResource("Surface", ActualThemeVariant, out var surface) && surface is IBrush b ? b : Brushes.White, new Rect(origin, new Size(label.Width, label.Height)).Inflate(new Thickness(6, 2)), 3);
        context.DrawText(label, origin);
        return true;
    }

    private FormattedText Text(string text, IBrush? brush, double size, FontWeight weight = FontWeight.Normal) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Avalonia.Controls.Documents.TextElement.GetFontFamily(this), FontStyle.Normal, weight), size, brush);

    private sealed class RulerPeer(GoalRuler owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override string? GetNameCore() => AutomationProperties.GetName(owner);
    }
}
