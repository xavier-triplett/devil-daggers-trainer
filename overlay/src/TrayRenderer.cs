using System.Drawing;
using System.Windows.Forms;

namespace DevilDaggersTrainer;

// Keep Windows' menu navigation, sizing and DPI handling.
internal sealed class TrayRenderer : ToolStripProfessionalRenderer
{
    private static readonly Color Silver = Color.FromArgb(224, 226, 228);
    private static readonly Color Gold = Color.FromArgb(255, 214, 116);

    public TrayRenderer()
    {
        RoundedEdges = false;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) =>
        e.Graphics.FillRectangle(Brushes.Black, e.AffectedBounds);

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) =>
        e.Graphics.DrawRectangle(Pens.DimGray, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        using SolidBrush selected = new(Color.FromArgb(44, 27, 13));
        e.Graphics.FillRectangle(selected, 0, 0, e.Item.Width, e.Item.Height);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled ? Color.Gray : e.Item.Selected ? Gold : Silver;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item?.Selected == true ? Gold : Silver;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        Rectangle box = e.ImageRectangle;
        int x = box.Left + box.Width / 2, y = box.Top + box.Height / 2, r = box.Height / 3;
        using SolidBrush gem = new(e.Item.Enabled ? Gold : Color.Gray);
        e.Graphics.FillPolygon(gem, new Point[] { new(x, y-r), new(x+r, y), new(x, y+r), new(x-r, y) });
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) =>
        e.Graphics.DrawLine(Pens.DimGray, 4, e.Item.Height / 2, e.Item.Width - 4, e.Item.Height / 2);
}
