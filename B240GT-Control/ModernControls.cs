using System.Drawing.Drawing2D;
using System.ComponentModel;

namespace B240GTControl;

internal static class ModernDrawing
{
    public static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
    {
        var diameter = Math.Max(2, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
        var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));
        var path = new GraphicsPath();
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Color Blend(Color foreground, Color background, float amount)
    {
        amount = Math.Clamp(amount, 0F, 1F);
        return Color.FromArgb(
            (int)Math.Round(foreground.A * amount + background.A * (1F - amount)),
            (int)Math.Round(foreground.R * amount + background.R * (1F - amount)),
            (int)Math.Round(foreground.G * amount + background.G * (1F - amount)),
            (int)Math.Round(foreground.B * amount + background.B * (1F - amount)));
    }

    public static void ApplyRoundedRegion(Control control, int radius)
    {
        if (control.IsDisposed || control.Width <= 0 || control.Height <= 0)
            return;

        using var path = RoundedRectangle(
            new Rectangle(0, 0, control.Width, control.Height),
            Math.Max(1, radius));
        var previous = control.Region;
        control.Region = new Region(path);
        previous?.Dispose();
    }

    public static Color ResolveSurfaceColor(Control? parent, Color fallback)
    {
        for (var control = parent; control is not null; control = control.Parent)
        {
            if (control is RoundedPanel roundedPanel)
                return roundedPanel.PanelColor;
            if (control.BackColor.A == 255)
                return control.BackColor;
        }
        return fallback;
    }
}

internal sealed class RoundedButton : Button
{
    private bool _hovered;
    private bool _pressed;
    private int _cornerRadius = 12;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int CornerRadius
    {
        get => _cornerRadius;
        set
        {
            var radius = Math.Max(1, value);
            if (_cornerRadius == radius)
                return;
            _cornerRadius = radius;
            ModernDrawing.ApplyRoundedRegion(this, _cornerRadius);
            Invalidate();
        }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color NormalColor { get; set; } = Color.FromArgb(53, 199, 255);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color HoverColor { get; set; } = Color.FromArgb(82, 210, 255);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color PressedColor { get; set; } = Color.FromArgb(32, 166, 220);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color DisabledColor { get; set; } = Color.FromArgb(54, 61, 78);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color ButtonTextColor { get; set; } = Color.FromArgb(8, 12, 20);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color BorderColor { get; set; } = Color.FromArgb(24, 255, 255, 255);

    public RoundedButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ModernDrawing.ApplyRoundedRegion(this, CornerRadius);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ModernDrawing.ApplyRoundedRegion(this, CornerRadius);
        Parent?.Invalidate(Bounds);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hovered = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        if (mevent.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture)
        {
            _pressed = false;
            Invalidate();
        }
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
        base.OnEnabledChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(ResolveSurfaceColor());
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        if (_pressed && Enabled)
            bounds = Rectangle.Inflate(new Rectangle(0, 1, Width - 1, Height - 2), -1, -1);
        using var path = ModernDrawing.RoundedRectangle(bounds, CornerRadius);
        var color = !Enabled ? DisabledColor : _pressed ? PressedColor : _hovered ? HoverColor : NormalColor;
        using var brush = new LinearGradientBrush(
            bounds,
            ModernDrawing.Blend(Color.White, color, _hovered ? .12F : .07F),
            color,
            LinearGradientMode.Vertical);
        using var border = new Pen(BorderColor, 1F);
        e.Graphics.FillPath(brush, path);
        e.Graphics.DrawPath(border, path);
        if (!_pressed && Enabled)
        {
            using var highlight = new Pen(Color.FromArgb(30, 255, 255, 255), 1F);
            e.Graphics.DrawArc(highlight, bounds.Left + CornerRadius / 2,
                bounds.Top + 1, Math.Max(1, bounds.Width - CornerRadius),
                Math.Max(1, CornerRadius), 190, 160);
        }
        if (Focused && ShowFocusCues)
        {
            using var focusPath = ModernDrawing.RoundedRectangle(
                Rectangle.Inflate(bounds, -3, -3), Math.Max(4, CornerRadius - 3));
            using var focusPen = new Pen(Color.FromArgb(220, 255, 255, 255), 1.4f)
            {
                DashStyle = DashStyle.Dot
            };
            e.Graphics.DrawPath(focusPen, focusPath);
        }
        TextRenderer.DrawText(e.Graphics, Text, Font, bounds, Enabled ? ButtonTextColor : Color.FromArgb(145, 153, 172),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }

    private Color ResolveSurfaceColor()
    {
        return ModernDrawing.ResolveSurfaceColor(Parent, Color.FromArgb(20, 27, 43));
    }
}

internal sealed class RoundedPanel : Panel
{
    private int _cornerRadius = 22;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int CornerRadius
    {
        get => _cornerRadius;
        set
        {
            var radius = Math.Max(1, value);
            if (_cornerRadius == radius)
                return;
            _cornerRadius = radius;
            ModernDrawing.ApplyRoundedRegion(this, _cornerRadius);
            Parent?.Invalidate(Bounds);
            Invalidate(true);
        }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color PanelColor { get; set; } = Color.FromArgb(20, 27, 43);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color BorderColor { get; set; } = Color.FromArgb(37, 48, 70);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color HighlightColor { get; set; } = Color.FromArgb(22, 255, 255, 255);

    public RoundedPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ModernDrawing.ApplyRoundedRegion(this, CornerRadius);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ModernDrawing.ApplyRoundedRegion(this, CornerRadius);
        Parent?.Invalidate(Bounds);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = ModernDrawing.RoundedRectangle(
            new Rectangle(0, 0, Width - 1, Height - 1), CornerRadius);
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        using var brush = new LinearGradientBrush(
            bounds,
            ModernDrawing.Blend(Color.White, PanelColor, .035F),
            PanelColor,
            LinearGradientMode.Vertical);
        using var pen = new Pen(BorderColor, 1);
        e.Graphics.FillPath(brush, path);
        e.Graphics.DrawPath(pen, path);
    }
}

internal sealed class ModernComboBox : Control
{
    private object? _selectedItem;
    private ContextMenuStrip? _dropDown;
    private bool _hovered;
    private bool _pressed;
    private int _cornerRadius = 11;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public List<object> Items { get; } = [];
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string DisplayMember { get; set; } = string.Empty;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color SurfaceColor { get; set; } = Color.FromArgb(10, 15, 25);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color BorderColor { get; set; } = Color.FromArgb(59, 75, 101);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color AccentColor { get; set; } = Color.FromArgb(142, 124, 255);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int CornerRadius
    {
        get => _cornerRadius;
        set
        {
            var radius = Math.Max(1, value);
            if (_cornerRadius == radius)
                return;
            _cornerRadius = radius;
            ModernDrawing.ApplyRoundedRegion(this, _cornerRadius);
            Invalidate();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public object? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (ReferenceEquals(_selectedItem, value))
                return;
            _selectedItem = value;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? SelectedIndexChanged;

    public ModernComboBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        ForeColor = Color.White;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.ComboBox;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ModernDrawing.ApplyRoundedRegion(this, CornerRadius);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ModernDrawing.ApplyRoundedRegion(this, CornerRadius);
        Parent?.Invalidate(Bounds);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(ResolveSurfaceColor());
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = ModernDrawing.RoundedRectangle(bounds, CornerRadius);
        var fillColor = !Enabled
            ? Color.FromArgb(32, 39, 54)
            : _pressed ? ModernDrawing.Blend(Color.Black, SurfaceColor, .14F)
            : _hovered ? ModernDrawing.Blend(Color.White, SurfaceColor, .055F)
            : SurfaceColor;
        using var fill = new SolidBrush(fillColor);
        using var border = new Pen(
            Enabled && (Focused || _dropDown is not null) ? AccentColor :
            Enabled ? BorderColor : Color.FromArgb(53, 61, 78),
            Focused || _dropDown is not null ? 1.6F : 1F);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(border, path);

        var arrowCenter = new Point(Width - 18, Height / 2 + 1);
        using var arrowPen = new Pen(
            Enabled ? AccentColor : Color.FromArgb(110, 119, 138), 1.8F)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        e.Graphics.DrawLines(arrowPen,
        [
            new Point(arrowCenter.X - 4, arrowCenter.Y - 2),
            new Point(arrowCenter.X, arrowCenter.Y + 2),
            new Point(arrowCenter.X + 4, arrowCenter.Y - 2)
        ]);

        var textBounds = new Rectangle(12, 0, Math.Max(0, Width - 42), Height);
        TextRenderer.DrawText(e.Graphics, DisplayText(_selectedItem), Font, textBounds,
            Enabled ? ForeColor : Color.FromArgb(145, 153, 172),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Enabled)
        {
            _pressed = true;
            Invalidate();
            Focus();
            OpenDropDown();
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hovered = false;
        if (_dropDown is null)
            _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        Invalidate();
        base.OnLostFocus(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            OpenDropDown();
            e.Handled = true;
            return;
        }
        if (e.KeyCode is not (Keys.Up or Keys.Down) || Items.Count == 0)
            return;
        var current = Math.Max(0, Items.IndexOf(_selectedItem!));
        SelectedItem = Items[Math.Clamp(current + (e.KeyCode == Keys.Down ? 1 : -1), 0, Items.Count - 1)];
        e.Handled = true;
    }

    private void OpenDropDown()
    {
        if (!Enabled || Items.Count == 0)
            return;
        _dropDown?.Close();
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = false,
            BackColor = Color.FromArgb(16, 23, 37),
            ForeColor = Color.White,
            Font = Font,
            Padding = new Padding(5),
            Renderer = new ModernMenuRenderer(AccentColor)
        };
        foreach (var item in Items)
        {
            var menuItem = new ToolStripMenuItem(DisplayText(item))
            {
                Tag = item,
                AutoSize = false,
                Width = Math.Max(Width - 12, 120),
                Height = 31,
                Checked = ReferenceEquals(item, _selectedItem)
            };
            menuItem.Click += (_, _) => SelectedItem = menuItem.Tag;
            menu.Items.Add(menuItem);
        }
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_dropDown, menu))
                _dropDown = null;
            _pressed = false;
            Invalidate();
            if (!IsDisposed && IsHandleCreated)
            {
                BeginInvoke(new Action(() =>
                {
                    if (!menu.IsDisposed)
                        menu.Dispose();
                }));
            }
        };
        _dropDown = menu;
        menu.Show(this, new Point(0, Height + 2));
    }

    private string DisplayText(object? item)
    {
        if (item is null)
            return string.Empty;
        if (string.IsNullOrWhiteSpace(DisplayMember))
            return item.ToString() ?? string.Empty;
        return item.GetType().GetProperty(DisplayMember)?.GetValue(item)?.ToString()
               ?? item.ToString() ?? string.Empty;
    }

    private Color ResolveSurfaceColor()
    {
        return ModernDrawing.ResolveSurfaceColor(Parent, Color.FromArgb(18, 25, 40));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _dropDown?.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class ModernMenuRenderer(Color accentColor) : ToolStripProfessionalRenderer
{
    private readonly Color _accentColor = accentColor;

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Color.FromArgb(59, 75, 101));
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var color = e.Item.Selected
            ? Color.FromArgb(48, 60, 86)
            : e.Item.Owner?.BackColor ?? Color.FromArgb(16, 23, 37);
        var bounds = new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);
        using var path = ModernDrawing.RoundedRectangle(bounds, 7);
        using var brush = new SolidBrush(color);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.FillPath(brush, path);
        if (e.Item is ToolStripMenuItem { Checked: true })
        {
            using var accent = new SolidBrush(_accentColor);
            e.Graphics.FillEllipse(accent, 8, bounds.Top + bounds.Height / 2 - 3, 6, 6);
        }
    }
}

internal sealed class ModernSlider : Control
{
    private int _minimum;
    private int _maximum = 100;
    private int _value;
    private bool _dragging;
    private bool _hovered;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Minimum
    {
        get => _minimum;
        set { _minimum = value; if (_maximum < value) _maximum = value; Value = _value; Invalidate(); }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Maximum
    {
        get => _maximum;
        set { _maximum = Math.Max(value, _minimum); Value = _value; Invalidate(); }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set
        {
            var clamped = Math.Clamp(value, _minimum, _maximum);
            if (_value == clamped)
                return;
            _value = clamped;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int TickFrequency { get; set; } = 10;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SmallChange { get; set; } = 1;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int LargeChange { get; set; } = 10;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color TrackColor { get; set; } = Color.FromArgb(43, 56, 79);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color FillColor { get; set; } = Color.FromArgb(142, 124, 255);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color ThumbColor { get; set; } = Color.FromArgb(88, 211, 255);

    public event EventHandler? ValueChanged;

    public ModernSlider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.Slider;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(ResolveSurfaceColor());
        const int side = 11;
        var trackY = Math.Max(8, Height / 2 - 2);
        var trackWidth = Math.Max(1, Width - side * 2);
        var ratio = _maximum == _minimum ? 0d : (_value - _minimum) / (double)(_maximum - _minimum);
        var thumbX = side + (int)Math.Round(trackWidth * ratio);
        using var trackPath = ModernDrawing.RoundedRectangle(new Rectangle(side, trackY, trackWidth, 4), 3);
        using var trackBrush = new SolidBrush(TrackColor);
        e.Graphics.FillPath(trackBrush, trackPath);
        if (thumbX > side)
        {
            using var fillPath = ModernDrawing.RoundedRectangle(new Rectangle(side, trackY, thumbX - side, 4), 3);
            using var fillBrush = new SolidBrush(FillColor);
            e.Graphics.FillPath(fillBrush, fillPath);
        }
        using var glow = new SolidBrush(Color.FromArgb(_dragging ? 92 : _hovered ? 60 : 34, ThumbColor));
        using var thumb = new SolidBrush(Enabled ? ThumbColor : Color.FromArgb(100, 112, 134));
        var glowSize = _dragging ? 24 : 20;
        var thumbSize = _dragging ? 16 : 14;
        e.Graphics.FillEllipse(glow, thumbX - glowSize / 2, trackY + 2 - glowSize / 2, glowSize, glowSize);
        e.Graphics.FillEllipse(thumb, thumbX - thumbSize / 2, trackY + 2 - thumbSize / 2, thumbSize, thumbSize);
        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(Color.FromArgb(190, FillColor), 1.2F);
            e.Graphics.DrawEllipse(focus, thumbX - 11, trackY - 9, 22, 22);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !Enabled)
            return;
        Focus();
        _dragging = true;
        Capture = true;
        SetValueFromX(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
            SetValueFromX(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _dragging = false;
            Capture = false;
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hovered = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Left:
            case Keys.Down: Value -= SmallChange; break;
            case Keys.Right:
            case Keys.Up: Value += SmallChange; break;
            case Keys.PageDown: Value -= LargeChange; break;
            case Keys.PageUp: Value += LargeChange; break;
            case Keys.Home: Value = Minimum; break;
            case Keys.End: Value = Maximum; break;
            default: return;
        }
        e.Handled = true;
    }

    private void SetValueFromX(int x)
    {
        const int side = 11;
        var ratio = Math.Clamp((x - side) / (double)Math.Max(1, Width - side * 2), 0, 1);
        Value = _minimum + (int)Math.Round((_maximum - _minimum) * ratio);
    }

    private Color ResolveSurfaceColor()
    {
        for (Control? control = Parent; control is not null; control = control.Parent)
        {
            if (control is RoundedPanel roundedPanel)
                return roundedPanel.PanelColor;
            if (control.BackColor.A == 255)
                return control.BackColor;
        }
        return Color.FromArgb(18, 25, 40);
    }
}

internal sealed class ModernToggle : CheckBox
{
    private bool _hovered;
    private bool _pressed;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color OnColor { get; set; } = Color.FromArgb(86, 115, 255);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color OffColor { get; set; } = Color.FromArgb(54, 61, 74);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color SecondaryTextColor { get; set; } = Color.FromArgb(151, 160, 178);

    public ModernToggle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        ForeColor = Color.White;
        Cursor = Cursors.Hand;
        AutoSize = false;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs eventargs)
    {
        _hovered = true;
        Invalidate();
        base.OnMouseEnter(eventargs);
    }

    protected override void OnMouseLeave(EventArgs eventargs)
    {
        _hovered = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(eventargs);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        if (mevent.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        Invalidate();
        base.OnCheckedChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(ResolveSurfaceColor());

        var textBounds = new Rectangle(0, 0, Math.Max(1, Width - 60), Height);
        TextRenderer.DrawText(e.Graphics, Text, Font, textBounds,
            Enabled ? ForeColor : SecondaryTextColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

        var trackWidth = 46;
        var trackHeight = 26;
        var track = new Rectangle(Width - trackWidth, (Height - trackHeight) / 2,
            trackWidth, trackHeight);
        if (_pressed)
            track = Rectangle.Inflate(track, -1, -1);
        var baseColor = Checked ? OnColor : OffColor;
        if (_hovered && Enabled)
            baseColor = ModernDrawing.Blend(Color.White, baseColor, .1F);
        if (!Enabled)
            baseColor = Color.FromArgb(42, 47, 58);
        using var trackPath = ModernDrawing.RoundedRectangle(track, track.Height / 2);
        using var trackBrush = new SolidBrush(baseColor);
        e.Graphics.FillPath(trackBrush, trackPath);

        var thumbSize = track.Height - 6;
        var thumbX = Checked
            ? track.Right - thumbSize - 3
            : track.Left + 3;
        var thumb = new Rectangle(thumbX, track.Top + 3, thumbSize, thumbSize);
        using var shadow = new SolidBrush(Color.FromArgb(52, 0, 0, 0));
        using var thumbBrush = new SolidBrush(
            Enabled ? Color.White : Color.FromArgb(158, 164, 176));
        e.Graphics.FillEllipse(shadow, thumb.X, thumb.Y + 1, thumb.Width, thumb.Height);
        e.Graphics.FillEllipse(thumbBrush, thumb);

        if (Focused && ShowFocusCues)
        {
            using var focus = new Pen(Color.FromArgb(205, OnColor), 1.3F);
            using var focusPath = ModernDrawing.RoundedRectangle(
                Rectangle.Inflate(track, 3, 3), track.Height / 2 + 3);
            e.Graphics.DrawPath(focus, focusPath);
        }
    }

    private Color ResolveSurfaceColor()
    {
        for (Control? control = Parent; control is not null; control = control.Parent)
        {
            if (control is RoundedPanel roundedPanel)
                return roundedPanel.PanelColor;
            if (control.BackColor.A == 255)
                return control.BackColor;
        }
        return Color.FromArgb(18, 21, 28);
    }
}

internal sealed class StatusBanner : Control
{
    private const int CornerRadius = 13;

    public StatusBanner()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        ForeColor = Color.FromArgb(155, 164, 182);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ModernDrawing.ApplyRoundedRegion(this, CornerRadius);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ModernDrawing.ApplyRoundedRegion(this, CornerRadius);
        Parent?.Invalidate(Bounds);
    }

    protected override void OnTextChanged(EventArgs e)
    {
        Invalidate();
        base.OnTextChanged(e);
    }

    protected override void OnForeColorChanged(EventArgs e)
    {
        Invalidate();
        base.OnForeColorChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(ResolveSurfaceColor());
        if (string.IsNullOrWhiteSpace(Text))
            return;

        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = ModernDrawing.RoundedRectangle(bounds, CornerRadius);
        var surface = ModernDrawing.Blend(ForeColor, ResolveSurfaceColor(), .12F);
        using var fill = new SolidBrush(surface);
        using var border = new Pen(Color.FromArgb(34, ForeColor), 1F);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(border, path);
        using var dot = new SolidBrush(ForeColor);
        e.Graphics.FillEllipse(dot, 12, Height / 2 - 3, 6, 6);
        var textBounds = new Rectangle(26, 0, Math.Max(1, Width - 36), Height);
        TextRenderer.DrawText(e.Graphics, Text, Font, textBounds, ForeColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }

    private Color ResolveSurfaceColor()
    {
        return ModernDrawing.ResolveSurfaceColor(Parent, Color.FromArgb(18, 21, 28));
    }
}

internal sealed class NavigationButton : Control
{
    private const int CornerRadius = 12;
    private bool _selected;
    private bool _hovered;
    private bool _pressed;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Glyph { get; set; } = "•";
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color AccentColor { get; set; } = Color.FromArgb(112, 127, 255);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value)
                return;
            _selected = value;
            Invalidate();
        }
    }

    public NavigationButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        ForeColor = Color.FromArgb(205, 211, 224);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
        Size = new Size(184, 44);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ModernDrawing.ApplyRoundedRegion(this, CornerRadius);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ModernDrawing.ApplyRoundedRegion(this, CornerRadius);
        Parent?.Invalidate(Bounds);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hovered = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _pressed = true;
            Focus();
            Invalidate();
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            OnClick(EventArgs.Empty);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(ResolveSurfaceColor());
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        if (_pressed)
            bounds = Rectangle.Inflate(new Rectangle(1, 1, Width - 2, Height - 2), -1, -1);
        if (Selected || _hovered || _pressed)
        {
            var background = Selected
                ? Color.FromArgb(47, 52, 68)
                : Color.FromArgb(_pressed ? 38 : 25, 255, 255, 255);
            using var path = ModernDrawing.RoundedRectangle(bounds, CornerRadius);
            using var fill = new SolidBrush(background);
            e.Graphics.FillPath(fill, path);
            if (Selected)
            {
                using var indicator = new SolidBrush(AccentColor);
                e.Graphics.FillEllipse(indicator, 11, Height / 2 - 3, 6, 6);
            }
        }

        var glyphBounds = new Rectangle(24, 0, 24, Height);
        using var glyphFont = new Font("Segoe UI Symbol", 11F, FontStyle.Regular);
        TextRenderer.DrawText(e.Graphics, Glyph, glyphFont,
            glyphBounds, Selected ? AccentColor : Color.FromArgb(146, 156, 176),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine);
        var textBounds = new Rectangle(56, 0, Math.Max(1, Width - 68), Height);
        TextRenderer.DrawText(e.Graphics, Text, Font, textBounds,
            Selected ? Color.White : ForeColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        if (Focused && ShowFocusCues)
        {
            using var path = ModernDrawing.RoundedRectangle(
                Rectangle.Inflate(bounds, -2, -2), 10);
            using var focus = new Pen(Color.FromArgb(180, AccentColor), 1.2F)
            {
                DashStyle = DashStyle.Dot
            };
            e.Graphics.DrawPath(focus, path);
        }
    }

    private Color ResolveSurfaceColor()
    {
        return ModernDrawing.ResolveSurfaceColor(Parent, Color.FromArgb(15, 17, 23));
    }
}

internal sealed class MetricProgressBar : Control
{
    private int _value;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set
        {
            var clamped = Math.Clamp(value, 0, 100);
            if (_value == clamped)
                return;
            _value = clamped;
            Invalidate();
        }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color TrackColor { get; set; } = Color.FromArgb(48, 53, 66);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color FillColor { get; set; } = Color.FromArgb(112, 127, 255);

    public MetricProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        TabStop = false;
        Height = 8;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ModernDrawing.ApplyRoundedRegion(this, Math.Max(1, Height / 2));
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        ModernDrawing.ApplyRoundedRegion(this, Math.Max(1, Height / 2));
        Parent?.Invalidate(Bounds);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(ResolveSurfaceColor());
        var bounds = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        using var trackPath = ModernDrawing.RoundedRectangle(bounds, Height / 2);
        using var track = new SolidBrush(TrackColor);
        e.Graphics.FillPath(track, trackPath);
        var fillWidth = (int)Math.Round(bounds.Width * Value / 100D);
        if (fillWidth <= 0)
            return;
        using var fillPath = ModernDrawing.RoundedRectangle(
            new Rectangle(bounds.X, bounds.Y, Math.Max(2, fillWidth), bounds.Height),
            Height / 2);
        using var fill = new LinearGradientBrush(
            bounds,
            ModernDrawing.Blend(Color.White, FillColor, .08F),
            FillColor,
            LinearGradientMode.Horizontal);
        e.Graphics.FillPath(fill, fillPath);
    }

    private Color ResolveSurfaceColor()
    {
        return ModernDrawing.ResolveSurfaceColor(Parent, Color.FromArgb(20, 23, 31));
    }
}

internal sealed class SettingsSectionPanel : Panel
{
    public SettingsSectionPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var line = new Pen(Color.FromArgb(22, 255, 255, 255), 1F);
        e.Graphics.DrawLine(line, 12, Math.Max(0, Height - 1),
            Math.Max(12, Width - 12), Math.Max(0, Height - 1));
    }
}

internal sealed class BufferedFlowLayoutPanel : FlowLayoutPanel
{
    public BufferedFlowLayoutPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
    }
}

internal sealed class ModernScrollHost : Panel
{
    private const int ScrollBarWidth = 6;
    private int _scrollOffset;
    private bool _draggingThumb;
    private int _thumbDragOffset;
    private Rectangle _trackBounds;
    private Rectangle _thumbBounds;
    private bool _updatingLayout;
    private int _viewportHeight = 1;
    private int _contentHeight = 1;
    private int _maximumOffset;
    private bool _hostHovered;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public BufferedFlowLayoutPanel Content { get; } = new()
    {
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoScroll = false,
        BackColor = Color.Transparent
    };
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Padding ContentPadding { get; set; } = new(18, 14, 24, 18);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color TrackColor { get; set; } = Color.FromArgb(32, 42, 60);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color ThumbColor { get; set; } = Color.FromArgb(95, 111, 142);
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color ThumbHoverColor { get; set; } = Color.FromArgb(142, 124, 255);

    public ModernScrollHost()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Controls.Add(Content);
        Content.Layout += (_, _) => UpdateScrollLayout();
        Content.ControlAdded += (_, e) =>
        {
            if (e.Control is not null)
                WireMouseWheel(e.Control);
        };
        MouseWheel += HandleMouseWheel;
        Content.MouseWheel += HandleMouseWheel;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hostHovered = true;
        InvalidateScrollBar();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hostHovered = false;
        InvalidateScrollBar();
        base.OnMouseLeave(e);
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        UpdateScrollLayout();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_thumbBounds.IsEmpty)
            return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var trackPath = ModernDrawing.RoundedRectangle(_trackBounds, ScrollBarWidth / 2);
        if (_hostHovered || _draggingThumb)
        {
            using var trackBrush = new SolidBrush(Color.FromArgb(90, TrackColor));
            e.Graphics.FillPath(trackBrush, trackPath);
        }
        using var thumbPath = ModernDrawing.RoundedRectangle(_thumbBounds, ScrollBarWidth / 2);
        var hovered = _thumbBounds.Contains(PointToClient(Cursor.Position));
        using var thumbBrush = new SolidBrush(hovered || _draggingThumb
            ? ThumbHoverColor
            : Color.FromArgb(_hostHovered ? 210 : 135, ThumbColor));
        e.Graphics.FillPath(thumbBrush, thumbPath);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _thumbBounds.IsEmpty)
            return;
        if (_thumbBounds.Contains(e.Location))
        {
            _draggingThumb = true;
            _thumbDragOffset = e.Y - _thumbBounds.Top;
            Capture = true;
            return;
        }
        if (_trackBounds.Contains(e.Location))
            SetOffsetFromThumbTop(e.Y - _thumbBounds.Height / 2);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = _thumbBounds.Contains(e.Location) || _draggingThumb ? Cursors.Hand : Cursors.Default;
        if (_draggingThumb)
            SetOffsetFromThumbTop(e.Y - _thumbDragOffset);
        InvalidateScrollBar();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            _draggingThumb = false;
            Capture = false;
        }
        base.OnMouseUp(e);
    }

    private void HandleMouseWheel(object? sender, MouseEventArgs e)
    {
        SetScrollOffset(_scrollOffset - Math.Sign(e.Delta) * 52);
        if (e is HandledMouseEventArgs handled)
            handled.Handled = true;
    }

    private void WireMouseWheel(Control control)
    {
        control.MouseWheel += HandleMouseWheel;
        foreach (Control child in control.Controls)
            WireMouseWheel(child);
        control.ControlAdded += (_, e) =>
        {
            if (e.Control is not null)
                WireMouseWheel(e.Control);
        };
    }

    private void UpdateScrollLayout()
    {
        if (_updatingLayout || ClientSize.Width <= 0 || ClientSize.Height <= 0)
            return;
        _updatingLayout = true;
        try
        {
            var contentWidth = Math.Max(1, ClientSize.Width - ContentPadding.Left - ContentPadding.Right);
            _viewportHeight = Math.Max(1, ClientSize.Height - ContentPadding.Top - ContentPadding.Bottom);
            var preferredHeight = Content.GetPreferredSize(new Size(contentWidth, 0)).Height;
            _contentHeight = Math.Max(_viewportHeight, preferredHeight);
            _maximumOffset = Math.Max(0, _contentHeight - _viewportHeight);
            _scrollOffset = Math.Clamp(_scrollOffset, 0, _maximumOffset);

            var targetBounds = new Rectangle(
                ContentPadding.Left, ContentPadding.Top - _scrollOffset,
                contentWidth, _contentHeight);
            if (Content.Bounds != targetBounds)
                Content.SetBounds(targetBounds.X, targetBounds.Y, targetBounds.Width, targetBounds.Height);
            UpdateScrollGeometry();
        }
        finally
        {
            _updatingLayout = false;
        }
    }

    private void SetScrollOffset(int offset)
    {
        var clamped = Math.Clamp(offset, 0, _maximumOffset);
        if (_scrollOffset == clamped)
            return;
        _scrollOffset = clamped;
        var targetTop = ContentPadding.Top - _scrollOffset;
        if (Content.Top != targetTop)
            Content.Top = targetTop;
        UpdateScrollGeometry();
    }

    private void SetOffsetFromThumbTop(int thumbTop)
    {
        if (_trackBounds.IsEmpty || _thumbBounds.IsEmpty)
            return;
        var travel = Math.Max(1, _trackBounds.Height - _thumbBounds.Height);
        var clampedTop = Math.Clamp(thumbTop, _trackBounds.Top, _trackBounds.Bottom - _thumbBounds.Height);
        SetScrollOffset((int)Math.Round(_maximumOffset *
            (clampedTop - _trackBounds.Top) / (double)travel));
    }

    private void UpdateScrollGeometry()
    {
        var previousBounds = UnionNonEmpty(_trackBounds, _thumbBounds);
        if (_maximumOffset <= 0)
        {
            _trackBounds = Rectangle.Empty;
            _thumbBounds = Rectangle.Empty;
        }
        else
        {
            _trackBounds = new Rectangle(ClientSize.Width - 11, ContentPadding.Top,
                ScrollBarWidth, _viewportHeight);
            var thumbHeight = Math.Max(42,
                (int)Math.Round(_trackBounds.Height * _viewportHeight / (double)_contentHeight));
            var travel = Math.Max(1, _trackBounds.Height - thumbHeight);
            var thumbTop = _trackBounds.Top +
                (int)Math.Round(travel * _scrollOffset / (double)_maximumOffset);
            _thumbBounds = new Rectangle(_trackBounds.X, thumbTop, ScrollBarWidth, thumbHeight);
        }
        var currentBounds = UnionNonEmpty(_trackBounds, _thumbBounds);
        var invalidBounds = UnionNonEmpty(previousBounds, currentBounds);
        if (!invalidBounds.IsEmpty)
            Invalidate(Rectangle.Inflate(invalidBounds, 3, 3));
    }

    private void InvalidateScrollBar()
    {
        var bounds = UnionNonEmpty(_trackBounds, _thumbBounds);
        if (!bounds.IsEmpty)
            Invalidate(Rectangle.Inflate(bounds, 3, 3));
    }

    private static Rectangle UnionNonEmpty(Rectangle first, Rectangle second)
    {
        if (first.IsEmpty)
            return second;
        if (second.IsEmpty)
            return first;
        return Rectangle.Union(first, second);
    }
}

internal sealed class ModernThemeList : ListBox
{
    private int _hotIndex = -1;

    public ModernThemeList()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = 42;
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        BackColor = Color.FromArgb(20, 23, 31);
        ForeColor = Color.White;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var hot = IndexFromPoint(e.Location);
        if (_hotIndex != hot)
        {
            _hotIndex = hot;
            Invalidate();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hotIndex = -1;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0)
            return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var background = new SolidBrush(BackColor);
        e.Graphics.FillRectangle(background, e.Bounds);
        var selected = (e.State & DrawItemState.Selected) != 0;
        var hot = e.Index == _hotIndex;
        var itemBounds = Rectangle.Inflate(e.Bounds, -3, -3);
        if (selected)
        {
            using var path = ModernDrawing.RoundedRectangle(itemBounds, 11);
            using var selectedBrush = new SolidBrush(Color.FromArgb(53, 62, 82));
            e.Graphics.FillPath(selectedBrush, path);
        }
        else if (hot)
        {
            using var path = ModernDrawing.RoundedRectangle(itemBounds, 11);
            using var hoverBrush = new SolidBrush(Color.FromArgb(30, 255, 255, 255));
            e.Graphics.FillPath(hoverBrush, path);
        }
        if (selected)
        {
            using var marker = new SolidBrush(Color.FromArgb(112, 127, 255));
            e.Graphics.FillEllipse(marker, itemBounds.Left + 8,
                itemBounds.Top + itemBounds.Height / 2 - 3, 6, 6);
        }
        var textBounds = new Rectangle(itemBounds.Left + (selected ? 23 : 12),
            itemBounds.Top, itemBounds.Width - (selected ? 31 : 20), itemBounds.Height);
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, textBounds,
            selected ? Color.White : Color.FromArgb(211, 216, 226),
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
            TextFormatFlags.SingleLine);
        if ((e.State & DrawItemState.Focus) != 0 && ShowFocusCues)
        {
            using var focus = new Pen(Color.FromArgb(180, 112, 127, 255), 1F)
            {
                DashStyle = DashStyle.Dot
            };
            using var focusPath = ModernDrawing.RoundedRectangle(
                Rectangle.Inflate(itemBounds, -2, -2), 9);
            e.Graphics.DrawPath(focus, focusPath);
        }
    }
}
