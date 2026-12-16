using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Circles
{
    public partial class CircleRectangular
    {
        private const string TeamName = "Team Name"; // put your team name here

        private static readonly Color Chrome = Color.FromArgb(249, 249, 251), Ink = Color.FromArgb(32, 36, 44),
            Active = Color.FromArgb(204, 228, 247), Line = Color.FromArgb(225, 227, 232);
        private readonly Dictionary<ToolKind, Button> toolButtons = new();
        private Panel sidePanel;
        private readonly Label shapeName = new() { AutoSize = true, ForeColor = Accent };
        private static readonly Color Accent = Color.FromArgb(0, 103, 192);
        private PointF mouseDoc;

        private int S(int v) => LogicalToDeviceUnits(v); // scales with Windows display scaling

        private void BuildInterface()
        {
            SuspendLayout();
            Font = new Font("Segoe UI", 9f);
            var area = Screen.PrimaryScreen.WorkingArea;
            MinimumSize = new Size(Math.Min(S(900), area.Width), Math.Min(S(600), area.Height));
            WindowState = FormWindowState.Maximized;

            borderColorButton.BackColor = Color.Black;
            fillColorButton.BackColor = Color.FromArgb(80, 145, 220);
            secondaryFillColorButton.BackColor = Color.White;

            canvasHost.Dock = DockStyle.Fill; canvasHost.AutoScroll = true; canvasHost.BackColor = Color.FromArgb(228, 231, 237);
            canvas.BackColor = canvasHost.BackColor;
            canvas.Paint += CanvasPaint; canvas.MouseDown += CanvasMouseDown; canvas.MouseMove += CanvasMouseMove;
            canvas.MouseUp += CanvasMouseUp; canvas.MouseWheel += CanvasMouseWheel;
            canvasHost.Controls.Add(canvas);
            canvasHost.SizeChanged += (s, e) => ResizePage();
            Shown += (s, e) => ResizePage();

            var side = BuildSidePanel();
            var ribbon = BuildRibbon();
            var status = BuildStatusBar();
            var menu = BuildMenu();
            var toolbar = BuildToolbar();
            // Docking runs from the last control added to the first, so Fill goes first.
            Controls.AddRange(new Control[] { canvasHost, side, status, ribbon, toolbar, menu });
            MainMenuStrip = menu;
            ResumeLayout(true);
            SetTool(ToolKind.Pencil);
        }

        private static string Nice(ToolKind k) => k switch
        {
            ToolKind.RightTriangle => "Right-angled triangle",
            ToolKind.Trapezoid => "Trapezium",
            ToolKind.EquilateralTriangle => "Equilateral triangle",
            ToolKind.IsoscelesTriangle => "Isosceles triangle",
            ToolKind.ScaleneTriangle => "Scalene triangle",
            ToolKind.ColorPicker => "Color picker",
            _ => string.Concat(k.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLower(c) : c.ToString()))
        };

        private MenuStrip BuildMenu()
        {
            var menu = new MenuStrip { BackColor = Color.White, ForeColor = Ink };
            void Add(string title, params (string, EventHandler, Keys)[] items)
            {
                var top = new ToolStripMenuItem(title);
                foreach (var (text, action, keys) in items)
                {
                    var item = new ToolStripMenuItem(text) { ShortcutKeys = keys };
                    item.Click += action;
                    top.DropDownItems.Add(item);
                }
                menu.Items.Add(top);
            }
            Add("File", ("New", NewDocument, Keys.Control | Keys.N), ("Open...", OpenDocument, Keys.Control | Keys.O), ("Save", SaveDocument, Keys.Control | Keys.S),
                ("Save As...", SaveAsDocument, Keys.Control | Keys.Shift | Keys.S), ("Import Image...", ImportImage, Keys.None), ("Export...", ExportImage, Keys.Control | Keys.E), ("Exit", (s, e) => Close(), Keys.None));
            Add("Edit", ("Undo", UndoAction, Keys.Control | Keys.Z), ("Redo", RedoAction, Keys.Control | Keys.Y), ("Cut", CutAction, Keys.Control | Keys.X), ("Copy", CopyAction, Keys.Control | Keys.C),
                ("Paste", PasteAction, Keys.Control | Keys.V), ("Duplicate", DuplicateAction, Keys.Control | Keys.D), ("Delete", DeleteAction, Keys.Delete), ("Select All", SelectAllAction, Keys.Control | Keys.A));
            var draw = new ToolStripMenuItem("Draw");
            ToolStripMenuItem Tool(ToolKind k, string text = null) => new(text ?? Nice(k), null, (s, e) => SetTool(k));
            ToolStripMenuItem Family(string title, params ToolKind[] kinds)
            {
                var m = new ToolStripMenuItem(title);
                foreach (var k in kinds) m.DropDownItems.Add(Tool(k));
                return m;
            }
            draw.DropDownItems.AddRange(new ToolStripItem[] {
                Tool(ToolKind.Line),
                Family("Triangle", ToolKind.EquilateralTriangle, ToolKind.IsoscelesTriangle, ToolKind.ScaleneTriangle, ToolKind.RightTriangle),
                Family("Rectangle", ToolKind.Rectangle, ToolKind.RoundedRectangle),
                Family("Circle", ToolKind.Circle, ToolKind.ConcentricCircles, ToolKind.Arc, ToolKind.Sector, ToolKind.HalfCircle, ToolKind.QuarterCircle, ToolKind.Segment),
                Family("Ellipse", ToolKind.Ellipse, ToolKind.EllipsePattern),
                Family("Polygon", ToolKind.Pentagon, ToolKind.Hexagon, ToolKind.Octagon, ToolKind.Polygon),
                Family("Quadrilateral", ToolKind.Quadrilateral, ToolKind.Parallelogram, ToolKind.Rhombus, ToolKind.Trapezoid, ToolKind.Diamond),
                Tool(ToolKind.Square), new ToolStripSeparator(), Tool(ToolKind.Pencil), Tool(ToolKind.Eraser), Tool(ToolKind.Text), Tool(ToolKind.Select) });
            menu.Items.Add(draw);
            Add("View", ("Zoom In", (s, e) => SetZoom(zoom * 1.25f), Keys.Control | Keys.Add), ("Zoom Out", (s, e) => SetZoom(zoom / 1.25f), Keys.Control | Keys.Subtract),
                ("Reset Zoom", (s, e) => SetZoom(1), Keys.Control | Keys.D0), ("Fit to Window", (s, e) => FitCanvas(), Keys.None),
                ("Grid View", (s, e) => gridBox.Checked = !gridBox.Checked, Keys.Control | Keys.G), ("Ruler", (s, e) => rulerBox.Checked = !rulerBox.Checked, Keys.Control | Keys.R),
                ("Side Panel", (s, e) => sidePanel.Visible = !sidePanel.Visible, Keys.F4), ("Full Screen", (s, e) => ToggleFullScreen(), Keys.F11));
            Add("Animation", ("Move", StartMoveAnimation, Keys.None), ("Rotate", StartRotateAnimation, Keys.None), ("Scale", StartScaleAnimation, Keys.None), ("Follow Path", StartPathAnimation, Keys.None),
                ("Start Animation", StartMoveAnimation, Keys.F5), ("Pause / Resume", PauseAnimation, Keys.F6), ("Stop Animation", StopAnimation, Keys.F7));
            Add("Help", ("User Guide", ShowGuide, Keys.F1), ("About", (s, e) => MessageBox.Show(this, "Graphics Editor – " + TeamName, "About"), Keys.None));
            return menu;
        }

        private ToolStrip BuildToolbar()
        {
            var bar = new ToolStrip
            {
                GripStyle = ToolStripGripStyle.Hidden,
                BackColor = Color.White,
                ForeColor = Ink,
                Padding = new Padding(S(6), S(2), 0, S(2)),
                Renderer = new ToolStripProfessionalRenderer { RoundedEdges = false }
            };
            void Add(string text, string tip, EventHandler action) => bar.Items.Add(new ToolStripButton(text, null, action) { ToolTipText = tip, Padding = new Padding(S(4), 0, S(4), 0) });
            Add("New", "New drawing (Ctrl+N)", NewDocument); Add("Open", "Open a .gef file (Ctrl+O)", OpenDocument); Add("Save", "Save (Ctrl+S)", SaveDocument);
            Add("Import", "Import an image", ImportImage); Add("Export", "Export as image (Ctrl+E)", ExportImage);
            bar.Items.Add(new ToolStripSeparator());
            Add("Undo", "Undo (Ctrl+Z)", UndoAction); Add("Redo", "Redo (Ctrl+Y)", RedoAction); Add("Delete", "Delete selection (Del)", DeleteAction);
            bar.Items.Add(new ToolStripSeparator());
            Add("Zoom In", "Zoom in", (s, e) => SetZoom(zoom * 1.25f)); Add("Zoom Out", "Zoom out", (s, e) => SetZoom(zoom / 1.25f)); Add("Reset Zoom", "100%", (s, e) => SetZoom(1));
            return bar;
        }

        private Control Labeled(string text, Control c) => Row(new Label { Text = text, Width = S(46), Height = S(26), TextAlign = ContentAlignment.MiddleLeft }, c);

        private Button Btn(string text, EventHandler action, int width, int height = 30, string tip = null)
        {
            var b = new Button { Text = text, Size = new Size(S(width), S(height)), FlatStyle = FlatStyle.Flat, BackColor = Chrome, ForeColor = Ink, Margin = new Padding(S(1)) };
            b.FlatAppearance.BorderColor = Line;
            b.FlatAppearance.MouseOverBackColor = Active;
            if (action != null) b.Click += action;
            toolTips.SetToolTip(b, tip ?? text);
            return b;
        }

        // Ribbon icons are rasterised with this project's own Bresenham lines.
        private Bitmap ShapeIcon(ToolKind kind)
        {
            int n = S(20);
            var bmp = new Bitmap(n, n);
            using var g = Graphics.FromImage(bmp);
            using var ink = new SolidBrush(Ink);
            var r = new RectangleF(2, 3, n - 5, n - 6);
            List<PointF> pts = GraphicsAlgorithms.IsArcKind(kind.ToString()) ? GraphicsAlgorithms.ArcOutline(kind.ToString(), new RectangleF(2, 2, n - 5, n - 5))
                : kind == ToolKind.Line ? new() { new(2, n - 3), new(n - 3, 2) }
                : kind is ToolKind.Ellipse or ToolKind.EllipsePattern ? GraphicsAlgorithms.SampleEllipse(r, 40)
                : kind is ToolKind.Circle or ToolKind.ConcentricCircles ? GraphicsAlgorithms.SampleEllipse(new RectangleF(2, 2, n - 5, n - 5), 40)
                : GraphicsAlgorithms.PolygonForKind(kind.ToString(), r);
            for (int i = 0; i < pts.Count - (kind == ToolKind.Arc ? 1 : 0); i++)
                foreach (var p in GraphicsAlgorithms.BresenhamLine(pts[i], pts[(i + 1) % pts.Count]))
                    g.FillRectangle(ink, p.X, p.Y, Math.Max(1, n / 16), Math.Max(1, n / 16));
            if (kind is ToolKind.ConcentricCircles or ToolKind.EllipsePattern)
                foreach (var p in GraphicsAlgorithms.MidpointCircle(new Point(n / 2, n / 2), n / 5)) g.FillRectangle(ink, p.X, p.Y, 1, 1);
            return bmp;
        }

        private Button ToolButton(ToolKind kind, bool icon)
        {
            var b = Btn(icon ? "" : Nice(kind), (s, e) => SetTool(kind), icon ? 32 : 92, icon ? 30 : 30, Nice(kind));
            if (icon) b.Image = ShapeIcon(kind);
            toolButtons[kind] = b;
            return b;
        }

        private static FlowLayoutPanel Flow(FlowDirection dir, params Control[] items)
        {
            var f = new FlowLayoutPanel { FlowDirection = dir, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
            f.Controls.AddRange(items);
            return f;
        }
        private static FlowLayoutPanel Row(params Control[] items) => Flow(FlowDirection.LeftToRight, items);
        private static FlowLayoutPanel Col(params Control[] items) => Flow(FlowDirection.TopDown, items);

        private Control Group(string title, Control body)
        {
            var box = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Margin = Padding.Empty, Padding = new Padding(S(6), S(3), S(7), 0), MinimumSize = new Size(0, S(138)) };
            box.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); box.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.Anchor = AnchorStyles.Top;
            box.Controls.Add(body);
            box.Controls.Add(new Label { Text = title, AutoSize = true, ForeColor = Color.DimGray, Anchor = AnchorStyles.Bottom });
            box.Paint += (s, e) => { using var pen = new Pen(Line); e.Graphics.DrawLine(pen, box.Width - 1, S(6), box.Width - 1, box.Height - S(6)); };
            return box;
        }

        private ComboBox Combo(ComboBox c, int width, int selected, params string[] items)
        {
            c.DropDownStyle = ComboBoxStyle.DropDownList; c.Width = S(width);
            c.Items.AddRange(items); c.SelectedIndex = selected;
            return c;
        }

        private Control BuildRibbon()
        {
            var clipboardGroup = Col(Btn("Paste", PasteAction, 64), Btn("Cut", CutAction, 64), Btn("Copy", CopyAction, 64));

            var tools = Col();
            foreach (var k in new[] { ToolKind.Select, ToolKind.Pencil, ToolKind.Eraser, ToolKind.Text, ToolKind.ColorPicker })
                tools.Controls.Add(ToolButton(k, false));
            tools.FlowDirection = FlowDirection.TopDown; tools.WrapContents = true; tools.AutoSize = false;
            tools.Size = new Size(S(188), S(98));

            var shapes = new FlowLayoutPanel { Size = new Size(S(310), S(98)), Margin = Padding.Empty };
            var others = new[] { ToolKind.Select, ToolKind.Pencil, ToolKind.Eraser, ToolKind.Text, ToolKind.ColorPicker };
            foreach (var k in Enum.GetValues<ToolKind>().Except(others)) shapes.Controls.Add(ToolButton(k, true));

            Combo(lineStyleBox, 120, 0, "Solid", "Dash", "Dot", "DashDot");
            Combo(brushStyleBox, 120, 0, "Round", "Square", "Fine", "Marker");
            widthBox.Minimum = 1; widthBox.Maximum = 20; widthBox.Value = 2; widthBox.Width = S(120);
            toolTips.SetToolTip(widthBox, "Line width"); toolTips.SetToolTip(lineStyleBox, "Line style"); toolTips.SetToolTip(brushStyleBox, "Brush");
            var stroke = Col(Labeled("Brush", brushStyleBox), Labeled("Width", widthBox), Labeled("Style", lineStyleBox));

            Combo(lineAlgorithmBox, 140, 1, "DDA", "Bresenham");
            Combo(circleAlgorithmBox, 140, 0, "Midpoint Circle", "Bresenham Circle");
            var algorithms = Col(Labeled("Line", lineAlgorithmBox), Labeled("Circle", circleAlgorithmBox), Labeled("Ellipse", new Label { Text = "Midpoint", AutoSize = true, Margin = new Padding(S(3), S(5), 0, 0) }));

            borderColorButton.Text = "Outline"; fillColorButton.Text = "Fill";
            foreach (var b in new[] { borderColorButton, fillColorButton })
            {
                b.Size = new Size(S(62), S(44)); b.FlatStyle = FlatStyle.Flat;
                b.BackColorChanged += (s, e) => ((Button)s).ForeColor = ((Button)s).BackColor.GetBrightness() > .55f ? Color.Black : Color.White;
                b.ForeColor = Color.White;
            }
            borderColorButton.Click += (s, e) => ChooseColor(true);
            fillColorButton.Click += (s, e) => ChooseColor(false);
            var palette = new FlowLayoutPanel { Size = new Size(S(200), S(72)), Margin = Padding.Empty };
            foreach (var hex in "000000,7F7F7F,880015,ED1C24,FF7F27,FFF200,22B14C,00A2E8,3F48CC,A349A4,FFFFFF,C3C3C3,B97A57,FFAEC9,FFC90E,EFE4B0,B5E61D,99D9EA,7092BE,C8BFE7".Split(','))
            {
                var color = ColorTranslator.FromHtml("#" + hex);
                var swatch = Btn("", null, 18, 22, "Left click: outline. Right click: fill.");
                swatch.BackColor = color; swatch.FlatAppearance.MouseOverBackColor = color;
                swatch.MouseUp += (s, e) =>
                {
                    if (e.Button == MouseButtons.Right) { fillColorButton.BackColor = color; fillBox.Checked = true; }
                    else borderColorButton.BackColor = color;
                    if (selected.Count > 0) ApplyAppearance(null, EventArgs.Empty);
                };
                palette.Controls.Add(swatch);
            }
            var colors = Row(Col(borderColorButton, fillColorButton), palette);

            var ribbon = Row(Group("Clipboard", clipboardGroup), Group("Tools", tools), Group("Shapes", Col(shapes, shapeName)),
                Group("Stroke", stroke), Group("Colors", colors), Group("Algorithms", algorithms));
            ribbon.AutoSize = false; ribbon.AutoScroll = true; ribbon.Dock = DockStyle.Top; ribbon.Height = S(162); ribbon.BackColor = Chrome;
            return ribbon;
        }

        private Control BuildSidePanel()
        {
            var tabs = new TabControl { Dock = DockStyle.Fill };
            void Tab(string title, params Control[] items)
            {
                var page = new TabPage(title) { BackColor = Color.White };
                var col = Col(items);
                col.AutoSize = false; col.AutoScroll = true; col.Dock = DockStyle.Fill; col.Padding = new Padding(S(8));
                page.Controls.Add(col); tabs.TabPages.Add(page);
            }
            Label Cap(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(S(2), S(8), 0, S(2)) };
            NumericUpDown Num(NumericUpDown n, int min, int max, int value)
            {
                n.Minimum = min; n.Maximum = max; n.Value = value; n.DecimalPlaces = 2; n.Increment = .25m; n.Width = S(108);
                return n;
            }

            fillBox.Text = "Fill shapes"; fillBox.AutoSize = true;
            Combo(fillModeBox, 220, 0, "Solid", "Linear gradient", "Radial gradient", "Horizontal pattern", "Vertical pattern", "Cross pattern", "Diagonal pattern", "Zig-zag pattern", "Hatch pattern");
            secondaryFillColorButton.Text = "Second fill color"; secondaryFillColorButton.Size = new Size(S(220), S(30));
            secondaryFillColorButton.Click += (s, e) => ChooseSecondaryFillColor();
            Tab("Style", fillBox, Cap("Fill style"), fillModeBox, secondaryFillColorButton, Btn("Apply to selection", ApplyAppearance, 220));

            EventHandler Turn(float d) => (s, e) => ApplyToSelection(o => o.Rotate(d));
            var moveX = Num(new NumericUpDown(), -5000, 5000, 20);
            var moveY = Num(new NumericUpDown(), -5000, 5000, 20);
            Tab("Transform", Cap("Translate X / Y"), Row(moveX, moveY),
                Btn("Translate", (s, e) => ApplyToSelection(o => o.Translate((float)moveX.Value, (float)moveY.Value)), 220),
                Cap("Rotate"), Row(Btn("45°", Turn(45), 72), Btn("90°", Turn(90), 72), Btn("180°", Turn(180), 72)),
                Row(Num(angleBox, -3600, 3600, 0), Btn("Rotate", (s, e) => ApplyToSelection(o => o.Rotate((float)angleBox.Value)), 108)),
                Cap("Scale X / Y"), Row(Num(scaleXBox, -20, 20, 1), Num(scaleYBox, -20, 20, 1)),
                Btn("Scale", (s, e) => ApplyToSelection(o => o.Scale((float)scaleXBox.Value, (float)scaleYBox.Value)), 220),
                Cap("Shear X / Y"), Row(Num(shearXBox, -10, 10, 0), Num(shearYBox, -10, 10, 0)),
                Btn("Shear", (s, e) => ApplyToSelection(o => o.Shear((float)shearXBox.Value, (float)shearYBox.Value)), 220),
                Cap("Reflect"), Row(Btn("X axis", (s, e) => ApplyToSelection(o => o.ReflectX()), 72), Btn("Y axis", (s, e) => ApplyToSelection(o => o.ReflectY()), 72),
                    Btn("Origin", (s, e) => ApplyToSelection(o => o.ReflectOrigin()), 72)));

            selectionLabel.AutoSize = true; selectionLabel.Text = "No object selected";
            layerList.Size = new Size(S(220), S(220)); layerList.SelectedIndexChanged += LayerListChanged;
            Tab("Layers", selectionLabel, layerList,
                Row(Btn("Bring front", (s, e) => ChangeZOrder(true), 108), Btn("Send back", (s, e) => ChangeZOrder(false), 108)),
                Row(Btn("Hide / Show", (s, e) => ToggleVisibility(), 108), Btn("Lock / Unlock", (s, e) => ToggleLock(), 108)));

            gridBox.Text = "Show grid"; gridBox.Checked = true; rulerBox.Text = "Show ruler";
            snapGridBox.Text = "Snap to grid"; symmetryBox.Text = "Mirror drawing";
            foreach (var c in new[] { gridBox, rulerBox, snapGridBox, symmetryBox }) c.AutoSize = true;
            gridBox.CheckedChanged += (s, e) => canvas.Invalidate();
            rulerBox.CheckedChanged += (s, e) => ResizePage();
            gridSizeBox.Minimum = 5; gridSizeBox.Maximum = 200; gridSizeBox.Value = 50; gridSizeBox.Width = S(108);
            gridSizeBox.ValueChanged += (s, e) => canvas.Invalidate();
            Tab("Canvas", gridBox, rulerBox, snapGridBox, symmetryBox, Cap("Grid size"), gridSizeBox);

            sidePanel = new Panel { Dock = DockStyle.Right, Width = S(256) };
            sidePanel.Controls.Add(tabs);
            return sidePanel;
        }

        private Control BuildStatusBar()
        {
            var bar = new Panel { Dock = DockStyle.Bottom, Height = S(34), BackColor = Color.White, Padding = new Padding(S(8), S(2), S(8), 0) };
            statusLabel.Dock = DockStyle.Fill; statusLabel.TextAlign = ContentAlignment.MiddleLeft; statusLabel.ForeColor = Ink;
            zoomBox.Minimum = 25; zoomBox.Maximum = 400; zoomBox.Increment = 25; zoomBox.Value = 100; zoomBox.Width = S(64);
            zoomBox.ValueChanged += (s, e) => SetZoom((float)zoomBox.Value / 100f);
            var zoomRow = Row(Btn("Fit", (s, e) => FitCanvas(), 44, 27), Btn("-", (s, e) => SetZoom(zoom / 1.25f), 30, 27, "Zoom out"), zoomBox,
                new Label { Text = "%", AutoSize = true, Margin = new Padding(0, S(6), 0, 0) }, Btn("+", (s, e) => SetZoom(zoom * 1.25f), 30, 27, "Zoom in"));
            zoomRow.Dock = DockStyle.Right;
            bar.Controls.Add(statusLabel); bar.Controls.Add(zoomRow);
            return bar;
        }

        private void SetTool(ToolKind tool)
        {
            currentTool = tool;
            canvas.Cursor = tool == ToolKind.Select ? Cursors.Default : Cursors.Cross;
            foreach (var pair in toolButtons) pair.Value.BackColor = pair.Key == tool ? Active : Chrome;
            foreach (var pair in toolButtons) pair.Value.FlatAppearance.BorderColor = pair.Key == tool ? Accent : Line;
            shapeName.Text = "Selected: " + Nice(tool);
            UpdateStatus();
        }
    }

    internal sealed class CanvasPanel : Panel
    {
        public CanvasPanel() { DoubleBuffered = true; ResizeRedraw = true; }
    }

    public partial class CircleRectangular
    {
        private Bitmap sceneCache;
        private (Rectangle, float, int) sceneKey;

        // At 100% the page fills the workspace; at other zoom levels its size stays fixed.
        private void ResizePage()
        {
            canvasHost.AutoScrollPosition = Point.Empty;
            canvasOffset = rulerBox.Checked ? new PointF(22, 18) : PointF.Empty; // room only when rulers show
            if (zoom <= 1f && canvasHost.ClientSize.Width > 100 && canvasHost.ClientSize.Height > 100)
            {
                canvas.Size = new Size(1, 1);
                canvasHost.PerformLayout(); // drop old scrollbars before measuring
                float right = 0, bottom = 0; // never cut off existing shapes
                foreach (var o in objects) { right = Math.Max(right, o.WorldBounds.Right); bottom = Math.Max(bottom, o.WorldBounds.Bottom); }
                pageW = (int)Math.Max(Math.Floor((canvasHost.ClientSize.Width - canvasOffset.X) / zoom), right);
                pageH = (int)Math.Max(Math.Floor((canvasHost.ClientSize.Height - canvasOffset.Y) / zoom), bottom);
            }
            canvas.Size = new Size((int)Math.Ceiling(pageW * zoom + canvasOffset.X), (int)Math.Ceiling(pageH * zoom + canvasOffset.Y));
            canvas.Location = Point.Empty;
            canvas.Invalidate();
        }

        // While dragging, finished shapes come from a cached bitmap; only the active shape is redrawn.
        private void DrawScene(Graphics g)
        {
            bool dragging = moving || resizing || editingVertex >= 0;
            if (!dragging && !drawing && !polygonDrawing && !selectingRegion)
            {
                sceneCache?.Dispose(); sceneCache = null;
                DrawGrid(g);
                foreach (var o in objects) DrawShape(g, o, false);
                return;
            }
            var view = Rectangle.Intersect(canvas.ClientRectangle, new Rectangle(-canvas.Left, -canvas.Top, canvasHost.ClientSize.Width, canvasHost.ClientSize.Height));
            if (view.Width <= 0 || view.Height <= 0) return;
            var key = (view, zoom, objects.Count);
            if (sceneCache == null || sceneKey != key)
            {
                sceneCache?.Dispose();
                sceneCache = new Bitmap(view.Width, view.Height, g);
                sceneKey = key;
                using var cg = Graphics.FromImage(sceneCache);
                cg.Clear(canvas.BackColor);
                cg.TranslateTransform(-view.X, -view.Y);
                cg.FillRectangle(Brushes.White, canvasOffset.X, canvasOffset.Y, pageW * zoom, pageH * zoom);
                DrawGrid(cg);
                foreach (var o in objects) if (!dragging || !selected.Contains(o)) DrawShape(cg, o, false);
            }
            g.DrawImage(sceneCache, view);
            if (dragging) foreach (var o in selected) DrawShape(g, o, false);
            if (preview != null) DrawShape(g, preview, false);
        }
    }
}