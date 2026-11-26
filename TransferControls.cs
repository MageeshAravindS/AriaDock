using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;
using System.Windows.Forms;

sealed class RoundedButton : Button {
    static readonly System.Resources.ResourceManager Icons=new System.Resources.ResourceManager("buttons",typeof(RoundedButton).Assembly);
    static readonly System.Collections.Generic.Dictionary<string,Image> Cache=new System.Collections.Generic.Dictionary<string,Image>();
    internal static Image IconAt(string name,int pixels) {
        int size=64;
        foreach(int candidate in new[]{16,20,24,28,32,40,48,64}) if(candidate>=pixels) { size=candidate; break; }
        string key=name+"-"+size;
        Image image;
        if(!Cache.TryGetValue(key,out image)) {
            using(var stream=new System.IO.MemoryStream((byte[])Icons.GetObject(key)))
            using(var loaded=Image.FromStream(stream)) image=new Bitmap(loaded);
            Cache.Add(key,image);
        }
        return image;
    }
    internal string IconName;
    internal void UpdateIcon() {
        Image=IconName==null?null:IconAt(IconName,LogicalToDeviceUnits(16));
        TextImageRelation=TextImageRelation.ImageBeforeText;
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); UpdateIcon(); }
    GraphicsPath cornerMask;
    public RoundedButton() { DoubleBuffered=true; }
    protected override void OnDpiChangedAfterParent(EventArgs e) {
        base.OnDpiChangedAfterParent(e); UpdateIcon(); RebuildCorners();
    }
    protected override void OnSizeChanged(EventArgs e) {
        base.OnSizeChanged(e); RebuildCorners();
    }
    void RebuildCorners() {
        if(cornerMask!=null) { cornerMask.Dispose(); cornerMask=null; }
        float d=Math.Min(Math.Min(Width,Height),LogicalToDeviceUnits(12));
        if(d<2) return;
        // Alternate fill leaves the rounded interior untouched, including native focus cues.
        var mask=new GraphicsPath(FillMode.Alternate);
        mask.AddRectangle(new RectangleF(-2,-2,Width+4,Height+4));
        mask.StartFigure();
        mask.AddArc(0,0,d,d,180,90);
        mask.AddArc(Width-d,0,d,d,270,90);
        mask.AddArc(Width-d,Height-d,d,d,0,90);
        mask.AddArc(0,Height-d,d,d,90,90);
        mask.CloseFigure(); cornerMask=mask; Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        if(cornerMask==null || Parent==null) return;
        var state=e.Graphics.Save();
        try {
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode=PixelOffsetMode.Half;
            using(var brush=new SolidBrush(Parent.BackColor)) e.Graphics.FillPath(brush,cornerMask);
        } finally { e.Graphics.Restore(state); }
    }
    protected override void Dispose(bool disposing) {
        if(disposing && cornerMask!=null) { cornerMask.Dispose(); cornerMask=null; }
        base.Dispose(disposing);
    }
}
partial class DownloadManager {
    static readonly Regex TransferPercent=new Regex(@"\((\d{1,3})%\)");
    void UpdatePercent(ListViewItem row,string transfer) {
        if(State(row)=="Seeding") return;
        var match=TransferPercent.Match(transfer);
        string label=match.Success?Math.Min(100,int.Parse(match.Groups[1].Value))+"%":"—";
        if(row.SubItems[3].Text!=label) row.SubItems[3].Text=label;
    }
    void DrawProgress(object sender, DrawListViewSubItemEventArgs e) {
        if(e.ColumnIndex!=3) { e.DrawDefault=true; return; }
        var bounds=e.Bounds;
        bool selected=e.Item.Selected;
        Color background=selected?SystemColors.Highlight:queue.BackColor;
        using(var brush=new SolidBrush(background)) e.Graphics.FillRectangle(brush,bounds);
        int pad=queue.LogicalToDeviceUnits(6);
        int textWidth=TextRenderer.MeasureText("100%",queue.Font).Width;
        int width=Math.Max(0,bounds.Width-textWidth-3*pad);
        int height=Math.Max(3,queue.LogicalToDeviceUnits(6));
        var track=new Rectangle(bounds.Left+pad,bounds.Top+(bounds.Height-height)/2,width,height);
        int percent;
        int.TryParse(e.SubItem.Text.TrimEnd('%'),out percent);
        using(var brush=new SolidBrush(selected?SystemColors.HighlightText:Color.FromArgb(221,227,238)))
            e.Graphics.FillRectangle(brush,track);
        track.Width=width*percent/100;
        using(var brush=new SolidBrush(selected?Color.FromArgb(116,207,185):Color.FromArgb(55,121,110)))
            e.Graphics.FillRectangle(brush,track);
        TextRenderer.DrawText(e.Graphics,e.SubItem.Text,queue.Font,bounds,
            selected?SystemColors.HighlightText:queue.ForeColor,TextFormatFlags.Right|TextFormatFlags.VerticalCenter);
    }
}


