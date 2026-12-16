using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;

namespace Circles
{
    public enum ToolKind
    {
        Select, Pencil, Line, Rectangle, RoundedRectangle, Square, Ellipse, Circle, ColorPicker,
        ConcentricCircles, EllipsePattern, Triangle, EquilateralTriangle, IsoscelesTriangle, ScaleneTriangle, RightTriangle, Diamond, Rhombus,
        Parallelogram, Trapezoid, Quadrilateral, Pentagon, Hexagon, Octagon, Polygon, Eraser, Text,
        Arc, Sector, HalfCircle, QuarterCircle, Segment
    }

    public enum FillModeKind { Solid, LinearGradient, RadialGradient, Horizontal, Vertical, Cross, Diagonal, ZigZag, Hatch }

    public enum RasterAlgorithm
    {
        DDA,
        Bresenham,
        MidpointCircle,
        BresenhamCircle,
        MidpointEllipse
    }

    // A shape keeps its original geometry and a 2D affine matrix.
    // This lets the raster algorithms remain the source of the outline pixels
    // while translation, rotation, scaling, reflection and shearing are applied.
    public sealed class ShapeObject
    {
        public string Kind { get; set; } = "Rectangle";
        public List<PointF> Points { get; set; } = new();
        public int BorderArgb { get; set; } = Color.FromArgb(35, 42, 55).ToArgb();
        public int FillArgb { get; set; } = Color.Transparent.ToArgb();
        public float BorderWidth { get; set; } = 2;
        public DashStyle BorderStyle { get; set; } = DashStyle.Solid;
        public bool Filled { get; set; }
        public FillModeKind FillMode { get; set; } = FillModeKind.Solid;
        public int SecondaryFillArgb { get; set; } = Color.FromArgb(120, 175, 235).ToArgb();
        public bool Visible { get; set; } = true;
        public bool Locked { get; set; }
        public string Text { get; set; } = "";
        public string ImageBase64 { get; set; } = "";

        // x' = M11*x + M21*y + Dx; y' = M12*x + M22*y + Dy
        public float M11 { get; set; } = 1;
        public float M12 { get; set; }
        public float M21 { get; set; }
        public float M22 { get; set; } = 1;
        public float Dx { get; set; }
        public float Dy { get; set; }

        public RasterAlgorithm Algorithm { get; set; } = RasterAlgorithm.Bresenham;
        public Color BorderColor => Color.FromArgb(BorderArgb);
        public Color FillColor => Color.FromArgb(FillArgb);

        public ShapeObject Clone()
        {
            return new ShapeObject
            {
                Kind = Kind,
                Points = Points.Select(p => new PointF(p.X, p.Y)).ToList(),
                BorderArgb = BorderArgb,
                FillArgb = FillArgb,
                BorderWidth = BorderWidth,
                BorderStyle = BorderStyle,
                Filled = Filled,
                FillMode = FillMode,
                SecondaryFillArgb = SecondaryFillArgb,
                Visible = Visible,
                Locked = Locked,
                Text = Text,
                ImageBase64 = ImageBase64,
                M11 = M11,
                M12 = M12,
                M21 = M21,
                M22 = M22,
                Dx = Dx,
                Dy = Dy,
                Algorithm = Algorithm
            };
        }

        public PointF TransformPoint(PointF p)
        {
            return new PointF(
                M11 * p.X + M21 * p.Y + Dx,
                M12 * p.X + M22 * p.Y + Dy);
        }

        public RectangleF WorldBounds
        {
            get
            {
                List<PointF> outline = GraphicsAlgorithms.GetGeometryOutline(this);
                if (outline.Count == 0) return RectangleF.Empty;
                PointF[] transformed = outline.Select(TransformPoint).ToArray();
                float minX = transformed.Min(p => p.X);
                float maxX = transformed.Max(p => p.X);
                float minY = transformed.Min(p => p.Y);
                float maxY = transformed.Max(p => p.Y);
                return RectangleF.FromLTRB(minX, minY, maxX, maxY);
            }
        }

        public PointF Center
        {
            get
            {
                RectangleF b = WorldBounds;
                return new PointF(b.Left + b.Width / 2f, b.Top + b.Height / 2f);
            }
        }

        public void ApplyAffine(float a, float b, float c, float d, float tx, float ty)
        {
            if (Locked) return;
            float n11 = a * M11 + c * M12;
            float n21 = a * M21 + c * M22;
            float ndx = a * Dx + c * Dy + tx;
            float n12 = b * M11 + d * M12;
            float n22 = b * M21 + d * M22;
            float ndy = b * Dx + d * Dy + ty;
            M11 = n11; M21 = n21; Dx = ndx;
            M12 = n12; M22 = n22; Dy = ndy;
        }

        public void Translate(float dx, float dy) => ApplyAffine(1, 0, 0, 1, dx, dy);

        public void ApplyAroundCenter(float a, float b, float c, float d)
        {
            PointF p = Center;
            float tx = p.X - a * p.X - c * p.Y;
            float ty = p.Y - b * p.X - d * p.Y;
            ApplyAffine(a, b, c, d, tx, ty);
        }

        public void Rotate(float degrees)
        {
            double r = degrees * Math.PI / 180.0;
            float cs = (float)Math.Cos(r), sn = (float)Math.Sin(r);
            ApplyAroundCenter(cs, sn, -sn, cs);
        }

        public void Scale(float sx, float sy) => ApplyAroundCenter(sx, 0, 0, sy);
        public void ReflectX() => ApplyAroundCenter(1, 0, 0, -1);
        public void ReflectY() => ApplyAroundCenter(-1, 0, 0, 1);
        public void ReflectOrigin() => ApplyAroundCenter(-1, 0, 0, -1);
        public void Shear(float shx, float shy) => ApplyAroundCenter(1, shy, shx, 1);
    }

    public sealed class EditorDocument
    {
        public int Version { get; set; } = 1;
        public int CanvasWidth { get; set; } = 1600;
        public int CanvasHeight { get; set; } = 1000;
        public List<ShapeObject> Objects { get; set; } = new();
    }

    public static class GraphicsAlgorithms
    {
        // DDA line algorithm: increment the dominant coordinate in equal steps.
        public static List<Point> DdaLine(PointF start, PointF end)
        {
            int x0 = (int)Math.Round(start.X), y0 = (int)Math.Round(start.Y);
            int x1 = (int)Math.Round(end.X), y1 = (int)Math.Round(end.Y);
            int dx = x1 - x0, dy = y1 - y0;
            int steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
            var result = new List<Point>();
            if (steps == 0) { result.Add(new Point(x0, y0)); return result; }
            float xInc = dx / (float)steps, yInc = dy / (float)steps;
            float x = x0, y = y0;
            for (int i = 0; i <= steps; i++)
            {
                result.Add(new Point((int)Math.Round(x), (int)Math.Round(y)));
                x += xInc; y += yInc;
            }
            return result;
        }

        // Integer Bresenham line algorithm; supports every octant.
        public static List<Point> BresenhamLine(PointF start, PointF end)
        {
            int x0 = (int)Math.Round(start.X), y0 = (int)Math.Round(start.Y);
            int x1 = (int)Math.Round(end.X), y1 = (int)Math.Round(end.Y);
            var result = new List<Point>();
            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int error = dx + dy;
            while (true)
            {
                result.Add(new Point(x0, y0));
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * error;
                if (e2 >= dy) { error += dy; x0 += sx; }
                if (e2 <= dx) { error += dx; y0 += sy; }
            }
            return result;
        }

        // Midpoint circle algorithm with eight-way symmetry.
        public static List<Point> MidpointCircle(Point center, int radius)
        {
            var result = new HashSet<Point>();
            int x = 0, y = Math.Max(0, radius), decision = 1 - y;
            while (x <= y)
            {
                AddCircleSymmetry(result, center, x, y);
                x++;
                if (decision < 0) decision += 2 * x + 1;
                else { y--; decision += 2 * (x - y) + 1; }
            }
            return result.ToList();
        }

        // Bresenham circle algorithm with eight-way symmetry.
        public static List<Point> BresenhamCircle(Point center, int radius)
        {
            var result = new HashSet<Point>();
            int x = 0, y = Math.Max(0, radius), d = 3 - 2 * y;
            while (x <= y)
            {
                AddCircleSymmetry(result, center, x, y);
                if (d < 0) d += 4 * x + 6;
                else { d += 4 * (x - y) + 10; y--; }
                x++;
            }
            return result.ToList();
        }

        private static void AddCircleSymmetry(HashSet<Point> points, Point c, int x, int y)
        {
            points.Add(new Point(c.X + x, c.Y + y));
            points.Add(new Point(c.X - x, c.Y + y));
            points.Add(new Point(c.X + x, c.Y - y));
            points.Add(new Point(c.X - x, c.Y - y));
            points.Add(new Point(c.X + y, c.Y + x));
            points.Add(new Point(c.X - y, c.Y + x));
            points.Add(new Point(c.X + y, c.Y - x));
            points.Add(new Point(c.X - y, c.Y - x));
        }

        // Midpoint ellipse algorithm, plotting four-way symmetric points.
        public static List<Point> MidpointEllipse(Point center, int rx, int ry)
        {
            var result = new HashSet<Point>();
            rx = Math.Max(0, rx); ry = Math.Max(0, ry);
            if (rx == 0 || ry == 0)
                return BresenhamLine(new PointF(center.X - rx, center.Y - ry),
                                     new PointF(center.X + rx, center.Y + ry));

            double x = 0, y = ry;
            double rx2 = rx * rx, ry2 = ry * ry;
            double dx = 2 * ry2 * x, dy = 2 * rx2 * y;
            double p1 = ry2 - rx2 * ry + 0.25 * rx2;

            while (dx < dy)
            {
                AddEllipseSymmetry(result, center, (int)Math.Round(x), (int)Math.Round(y));
                x++; dx += 2 * ry2;
                if (p1 < 0) p1 += ry2 + dx;
                else { y--; dy -= 2 * rx2; p1 += ry2 + dx - dy; }
            }

            double p2 = ry2 * Math.Pow(x + 0.5, 2) + rx2 * Math.Pow(y - 1, 2) - rx2 * ry2;
            while (y >= 0)
            {
                AddEllipseSymmetry(result, center, (int)Math.Round(x), (int)Math.Round(y));
                y--; dy -= 2 * rx2;
                if (p2 > 0) p2 += rx2 - dy;
                else { x++; dx += 2 * ry2; p2 += rx2 - dy + dx; }
            }
            return result.ToList();
        }

        private static void AddEllipseSymmetry(HashSet<Point> points, Point c, int x, int y)
        {
            points.Add(new Point(c.X + x, c.Y + y));
            points.Add(new Point(c.X - x, c.Y + y));
            points.Add(new Point(c.X + x, c.Y - y));
            points.Add(new Point(c.X - x, c.Y - y));
        }

        public static List<Point> RasterLine(PointF a, PointF b, RasterAlgorithm algorithm)
        {
            return algorithm == RasterAlgorithm.DDA ? DdaLine(a, b) : BresenhamLine(a, b);
        }

        public static List<PointF> GetGeometryOutline(ShapeObject shape)
        {
            if (shape.Points.Count == 0) return new List<PointF>();
            if (shape.Kind == "Line" || shape.Kind == "Pencil")
                return shape.Points.ToList();
            if (shape.Kind == "Polygon")
            {
                if (shape.Points.Count > 2) return shape.Points.ToList();
                return PolygonForKind("Polygon", GetBounds(shape.Points));
            }
            if (shape.Kind == "Text" || shape.Kind == "Image")
            {
                RectangleF r = GetBounds(shape.Points);
                return new List<PointF> { new(r.Left, r.Top), new(r.Right, r.Top), new(r.Right, r.Bottom), new(r.Left, r.Bottom) };
            }
            if (shape.Points.Count < 2) return shape.Points.ToList();
            RectangleF b = GetBounds(shape.Points);
            if (IsArcKind(shape.Kind)) return ArcOutline(shape.Kind, b);
            if (shape.Kind == "Ellipse" || shape.Kind == "Circle" || shape.Kind == "ConcentricCircles" || shape.Kind == "EllipsePattern")
                return SampleEllipse(b, 72);
            return PolygonForKind(shape.Kind, b);
        }

        public static RectangleF GetBounds(IReadOnlyList<PointF> points)
        {
            float minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
            float minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
            return RectangleF.FromLTRB(minX, minY, maxX, maxY);
        }

        public static List<PointF> PolygonForKind(string kind, RectangleF r)
        {
            float l = r.Left, t = r.Top, rr = r.Right, b = r.Bottom;
            float cx = (l + rr) / 2f, cy = (t + b) / 2f;
            switch (kind)
            {
                case "Rectangle":
                case "Square":
                case "Image":
                    return new() { new(l, t), new(rr, t), new(rr, b), new(l, b) };
                case "RoundedRectangle":
                    return RoundedRectanglePoints(r);
                case "Triangle":
                case "IsoscelesTriangle":
                    return new() { new(cx, t), new(rr, b), new(l, b) };
                case "EquilateralTriangle":
                    return new() { new(cx, t), new(cx + (b - t) * .866f, b), new(cx - (b - t) * .866f, b) };
                case "ScaleneTriangle":
                    return new() { new(l + (rr - l) * .28f, t), new(rr, b), new(l, b - (b - t) * .18f) };
                case "RightTriangle":
                    return new() { new(l, t), new(l, b), new(rr, b) };
                case "Diamond":
                case "Rhombus":
                    return new() { new(cx, t), new(rr, cy), new(cx, b), new(l, cy) };
                case "Parallelogram":
                    return new() { new(l + (rr - l) * .25f, t), new(rr, t), new(rr - (rr - l) * .25f, b), new(l, b) };
                case "Trapezoid":
                    return new() { new(l + (rr - l) * .22f, t), new(rr - (rr - l) * .22f, t), new(rr, b), new(l, b) };
                case "Quadrilateral": return new() { new(l, t), new(cx, t + (b - t) * .18f), new(rr, b), new(l + (rr - l) * .12f, b) };
                case "Pentagon": return RegularPolygon(r, 5);
                case "Hexagon": return RegularPolygon(r, 6);
                case "Octagon": return RegularPolygon(r, 8);
                case "Polygon": return RegularPolygon(r, 5);
                default: return new() { new(l, t), new(rr, t), new(rr, b), new(l, b) };
            }
        }

        private static List<PointF> RoundedRectanglePoints(RectangleF r)
        {
            var points = new List<PointF>();
            float radius = Math.Min(Math.Min(r.Width, r.Height) * .18f, 24f);
            PointF[] centers = {
                new(r.Right-radius,r.Top+radius), new(r.Right-radius,r.Bottom-radius),
                new(r.Left+radius,r.Bottom-radius), new(r.Left+radius,r.Top+radius)
            };
            float[] starts = { -90, 0, 90, 180 };
            foreach (int corner in Enumerable.Range(0, 4))
                for (int i = 0; i <= 6; i++)
                {
                    double a = (starts[corner] + i * 90.0 / 6) * Math.PI / 180.0;
                    points.Add(new PointF(centers[corner].X + radius * (float)Math.Cos(a), centers[corner].Y + radius * (float)Math.Sin(a)));
                }
            return points;
        }

        public static List<PointF> RegularPolygon(RectangleF r, int sides)
        {
            var points = new List<PointF>();
            float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f;
            float rx = r.Width / 2f, ry = r.Height / 2f;
            for (int i = 0; i < sides; i++)
            {
                double a = -Math.PI / 2 + i * 2 * Math.PI / sides;
                points.Add(new PointF(cx + rx * (float)Math.Cos(a), cy + ry * (float)Math.Sin(a)));
            }
            return points;
        }

        public static List<PointF> SampleEllipse(RectangleF r, int segments)
        {
            var points = new List<PointF>();
            float cx = r.Left + r.Width / 2f, cy = r.Top + r.Height / 2f;
            for (int i = 0; i < segments; i++)
            {
                double a = i * 2 * Math.PI / segments;
                points.Add(new PointF(cx + r.Width / 2f * (float)Math.Cos(a), cy + r.Height / 2f * (float)Math.Sin(a)));
            }
            return points;
        }

        public static bool IsArcKind(string kind) => kind is "Arc" or "Sector" or "HalfCircle" or "QuarterCircle" or "Segment";

        // Start and sweep in degrees, clockwise on screen (0 = right, 270 = top).
        private static (double Start, double Sweep) Angles(string kind) => kind switch
        {
            "Arc" => (150, 240),
            "Sector" => (210, 120),
            "HalfCircle" => (180, 180),
            "QuarterCircle" => (270, 90),
            _ => (200, 140)
        };

        public static List<PointF> ArcOutline(string kind, RectangleF r)
        {
            var (start, sweep) = Angles(kind);
            float cx = r.Left + r.Width / 2, cy = r.Top + r.Height / 2, radius = Math.Min(r.Width, r.Height) / 2;
            var points = new List<PointF>();
            for (int i = 0; i <= 48; i++)
            {
                double a = (start + sweep * i / 48) * Math.PI / 180;
                points.Add(new PointF(cx + radius * (float)Math.Cos(a), cy + radius * (float)Math.Sin(a)));
            }
            if (kind is "Sector" or "QuarterCircle") points.Add(new PointF(cx, cy));
            return points;
        }

        // Curved part: midpoint/Bresenham circle pixels inside the angle range. Straight edges: line algorithm.
        private static List<Point> ArcRaster(ShapeObject shape)
        {
            RectangleF r = GetBounds(shape.Points);
            var (start, sweep) = Angles(shape.Kind);
            Point c = new((int)Math.Round(r.Left + r.Width / 2f), (int)Math.Round(r.Top + r.Height / 2f));
            int radius = (int)Math.Round(Math.Min(r.Width, r.Height) / 2f);
            var circle = shape.Algorithm == RasterAlgorithm.BresenhamCircle ? BresenhamCircle(c, radius) : MidpointCircle(c, radius);
            double Offset(Point p) => (Math.Atan2(p.Y - c.Y, p.X - c.X) * 180 / Math.PI - start + 720) % 360;
            var result = circle.Where(p => Offset(p) <= sweep).OrderBy(Offset).ToList();
            if (shape.Kind == "Arc") return result;
            var ends = ArcOutline(shape.Kind, r);
            PointF first = ends[0], last = ends[48];
            if (shape.Kind is "Sector" or "QuarterCircle")
            {
                result.AddRange(RasterLine(last, c, RasterAlgorithm.Bresenham));
                result.AddRange(RasterLine(c, first, RasterAlgorithm.Bresenham));
            }
            else result.AddRange(RasterLine(last, first, RasterAlgorithm.Bresenham));
            return result;
        }

        public static List<Point> GetRasterOutline(ShapeObject shape)
        {
            if (shape.Points.Count == 0) return new List<Point>();
            RasterAlgorithm lineAlgorithm = shape.Algorithm == RasterAlgorithm.DDA
                ? RasterAlgorithm.DDA : RasterAlgorithm.Bresenham;

            if (shape.Kind == "Line")
                return RasterLine(shape.Points[0], shape.Points[1], lineAlgorithm);
            if (shape.Kind == "Pencil")
            {
                var all = new List<Point>();
                for (int i = 1; i < shape.Points.Count; i++)
                {
                    var segment = RasterLine(shape.Points[i - 1], shape.Points[i], lineAlgorithm);
                    if (all.Count > 0 && segment.Count > 0) segment.RemoveAt(0);
                    all.AddRange(segment);
                }
                return all;
            }
            if (shape.Kind == "Circle" || shape.Kind == "ConcentricCircles" || shape.Kind == "Ellipse" || shape.Kind == "EllipsePattern")
            {
                RectangleF r = GetBounds(shape.Points);
                Point center = new((int)Math.Round(r.Left + r.Width / 2f), (int)Math.Round(r.Top + r.Height / 2f));
                if (shape.Kind == "Circle" || shape.Kind == "ConcentricCircles")
                {
                    int radius = (int)Math.Round(Math.Min(r.Width, r.Height) / 2f);
                    Func<int, List<Point>> circle = rr => shape.Algorithm == RasterAlgorithm.BresenhamCircle
                        ? BresenhamCircle(center, rr) : MidpointCircle(center, rr);
                    if (shape.Kind == "Circle") return circle(radius);
                    var rings = new List<Point>();
                    foreach (float factor in new[] { 1f, .68f, .36f }) rings.AddRange(circle(Math.Max(1, (int)Math.Round(radius * factor))));
                    return rings;
                }
                int rx = (int)Math.Round(r.Width / 2f), ry = (int)Math.Round(r.Height / 2f);
                if (shape.Kind == "Ellipse") return MidpointEllipse(center, rx, ry);
                var ellipses = new List<Point>();
                foreach (float factor in new[] { 1f, .68f, .36f }) ellipses.AddRange(MidpointEllipse(center, Math.Max(1, (int)Math.Round(rx * factor)), Math.Max(1, (int)Math.Round(ry * factor))));
                return ellipses;
            }

            if (IsArcKind(shape.Kind)) return ArcRaster(shape);

            List<PointF> vertices = GetGeometryOutline(shape);
            var result = new List<Point>();
            if (vertices.Count == 1) return new() { Point.Round(vertices[0]) };
            for (int i = 0; i < vertices.Count; i++)
            {
                var segment = RasterLine(vertices[i], vertices[(i + 1) % vertices.Count], lineAlgorithm);
                if (result.Count > 0 && segment.Count > 0) segment.RemoveAt(0);
                result.AddRange(segment);
            }
            return result;
        }
    }

    public partial class CircleRectangular : Form
    {
        private readonly List<ShapeObject> objects = new();
        private readonly List<ShapeObject> selected = new();
        private readonly Stack<List<ShapeObject>> undo = new();
        private readonly Stack<List<ShapeObject>> redo = new();

        private readonly CanvasPanel canvas = new();
        private readonly Panel propertiesPanel = new();
        private readonly Panel canvasHost = new();
        private readonly ToolTip toolTips = new();
        private readonly Label statusLabel = new();
        private readonly Label selectionLabel = new();
        private readonly ListBox layerList = new();
        private readonly ComboBox lineAlgorithmBox = new();
        private readonly ComboBox circleAlgorithmBox = new();
        private readonly ComboBox lineStyleBox = new();
        private readonly NumericUpDown widthBox = new();
        private readonly NumericUpDown angleBox = new();
        private readonly NumericUpDown scaleXBox = new();
        private readonly NumericUpDown scaleYBox = new();
        private readonly NumericUpDown shearXBox = new();
        private readonly NumericUpDown shearYBox = new();
        private readonly CheckBox fillBox = new();
        private readonly CheckBox gridBox = new();
        private readonly CheckBox rulerBox = new();
        private readonly NumericUpDown zoomBox = new();
        private readonly NumericUpDown gridSizeBox = new();
        private readonly ComboBox fillModeBox = new();
        private readonly Button secondaryFillColorButton = new();
        private readonly CheckBox snapGridBox = new();
        private readonly CheckBox symmetryBox = new();
        private readonly ComboBox brushStyleBox = new();
        private readonly Button borderColorButton = new();
        private readonly Button fillColorButton = new();
        private readonly System.Windows.Forms.Timer animationTimer = new();

        private ToolKind currentTool = ToolKind.Select;
        private ShapeObject preview;
        private ShapeObject clipboard;
        private PointF anchor, lastPointer;
        private RectangleF selectionRectangle;
        private bool drawing, moving, selectingRegion, resizing, fullScreen, polygonDrawing, finishPolygon;
        private PointF lastResizePointer;
        private int resizeHandle = -1;
        private int editingVertex = -1;
        private float zoom = 1f;
        private int pageW = 1600, pageH = 1000;
        private PointF canvasOffset = new(12, 12);
        private string currentFile = "";
        private string animationMode = "";
        private int animationDirection = 1;
        private int animationTickCount;
        private bool documentDirty;
        private FormWindowState previousWindowState;
        private FormBorderStyle previousBorderStyle;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            IncludeFields = true
        };

        public CircleRectangular()
        {
            Text = "Graphics Editor – " + TeamName;
            Width = 1480;
            Height = 920;
            MinimumSize = new Size(1100, 720);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(241, 243, 247);
            KeyPreview = true;
            BuildInterface();
            KeyDown += EditorKeyDown;
            FormClosing += EditorFormClosing;
            animationTimer.Interval = 30;
            animationTimer.Tick += AnimationTick;
            SetZoom(1f);
            RefreshLayers();
        }

        private void CanvasPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.None;
            g.Clear(Color.FromArgb(235, 237, 241));
            RectangleF page = new(canvasOffset.X, canvasOffset.Y, pageW * zoom, pageH * zoom);
            using (SolidBrush white = new(Color.White)) g.FillRectangle(white, page);
            using (Pen pageBorder = new(Color.FromArgb(190, 195, 204), 1)) g.DrawRectangle(pageBorder, page.X, page.Y, page.Width, page.Height);
            DrawScene(g);
            foreach (ShapeObject o in selected) DrawSelection(g, o);
            if (selectingRegion)
            {
                using (Pen p = new(Color.FromArgb(40, 110, 210), 1)) { p.DashStyle = DashStyle.Dash; g.DrawRectangle(p, RectangleFToScreen(selectionRectangle)); }
            }
            if (rulerBox.Checked) DrawRulers(g, page);
        }

        private RectangleF RectangleFToScreen(RectangleF r)
        {
            PointF a = ToScreen(new PointF(r.Left, r.Top)), b = ToScreen(new PointF(r.Right, r.Bottom));
            return RectangleF.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }

        private PointF ToScreen(PointF p) => new(canvasOffset.X + p.X * zoom, canvasOffset.Y + p.Y * zoom);
        private PointF ToDocument(Point p) => new((p.X - canvasOffset.X) / zoom, (p.Y - canvasOffset.Y) / zoom);

        private void DrawGrid(Graphics g)
        {
            if (!gridBox.Checked) return;
            using (Pen grid = new(Color.FromArgb(239, 241, 244), 1))
            {
                int step = gridSizeBox == null || gridSizeBox.Value < 1 ? 50 : (int)gridSizeBox.Value;
                for (int x = 0; x <= pageW; x += step) { PointF a = ToScreen(new PointF(x, 0)), b = ToScreen(new PointF(x, pageH)); g.DrawLine(grid, a, b); }
                for (int y = 0; y <= pageH; y += step) { PointF a = ToScreen(new PointF(0, y)), b = ToScreen(new PointF(pageW, y)); g.DrawLine(grid, a, b); }
            }
        }

        private void DrawRulers(Graphics g, RectangleF page)
        {
            using (SolidBrush bg = new(Color.FromArgb(248, 249, 251)))
            using (Pen pen = new(Color.FromArgb(190, 196, 205)))
            using (Font f = new("Segoe UI", 7))
            {
                g.FillRectangle(bg, page.X, page.Y - 18, page.Width, 18);
                g.FillRectangle(bg, page.X - 22, page.Y, 22, page.Height);
                g.DrawLine(pen, page.X, page.Y - 18, page.Right, page.Y - 18);
                g.DrawLine(pen, page.X - 22, page.Y, page.X, page.Y);
                for (int x = 0; x <= pageW; x += 100) { float sx = ToScreen(new PointF(x, 0)).X; g.DrawLine(pen, sx, page.Y - 18, sx, page.Y - 11); g.DrawString(x.ToString(), f, Brushes.DimGray, sx + 2, page.Y - 17); }
                for (int y = 0; y <= pageH; y += 100) { float sy = ToScreen(new PointF(0, y)).Y; g.DrawLine(pen, page.X - 22, sy, page.X - 15, sy); g.DrawString(y.ToString(), f, Brushes.DimGray, page.X - 21, sy + 1); }
            }
        }

        private void DrawShape(Graphics g, ShapeObject shape, bool forExport)
        {
            if (shape == null || !shape.Visible || shape.Points.Count == 0) return;
            float z = forExport ? 1 : zoom;
            PointF off = forExport ? PointF.Empty : canvasOffset;
            Func<PointF, PointF> map = p => { PointF q = shape.TransformPoint(p); return new PointF(off.X + q.X * z, off.Y + q.Y * z); };

            if (shape.Kind == "Image" && !string.IsNullOrEmpty(shape.ImageBase64))
            {
                try
                {
                    using MemoryStream ms = new(Convert.FromBase64String(shape.ImageBase64));
                    using Image image = Image.FromStream(ms);
                    RectangleF r = GraphicsAlgorithms.GetBounds(shape.Points);
                    PointF[] corners = { map(new PointF(r.Left, r.Top)), map(new PointF(r.Right, r.Top)), map(new PointF(r.Right, r.Bottom)), map(new PointF(r.Left, r.Bottom)) };
                    GraphicsState state = g.Save();
                    PointF center = map(new PointF(r.Left + r.Width / 2, r.Top + r.Height / 2));
                    // Imported raster images are placed using their transformed bounding box.
                    g.DrawImage(image, RectangleF.FromLTRB(corners.Min(p => p.X), corners.Min(p => p.Y), corners.Max(p => p.X), corners.Max(p => p.Y)));
                    g.Restore(state);
                }
                catch { }
                return;
            }

            if (shape.Filled && shape.Kind != "Line" && shape.Kind != "Pencil" && shape.Kind != "Text" && shape.Kind != "Arc")
            {
                List<PointF> fillPoints = GraphicsAlgorithms.GetGeometryOutline(shape).Select(map).ToList();
                if (fillPoints.Count >= 3) DrawShapeFill(g, shape, fillPoints.ToArray(), forExport);
            }

            if (shape.Kind == "Text")
            {
                PointF at = map(shape.Points[0]);
                using (SolidBrush brush = new(shape.BorderColor))
                using (Font font = new("Segoe UI", Math.Max(8, shape.BorderWidth * 6), FontStyle.Regular))
                    g.DrawString(shape.Text, font, brush, at);
                return;
            }

            List<Point> raster = GraphicsAlgorithms.GetRasterOutline(shape);
            if (raster.Count == 0) return;
            float size = Math.Max(1, shape.BorderWidth * z); if (brushStyleBox.SelectedIndex == 1) size = Math.Max(1, (float)Math.Ceiling(size * 1.5)); else if (brushStyleBox.SelectedIndex == 2) size = Math.Max(1, size * .55f); else if (brushStyleBox.SelectedIndex == 3) size = Math.Max(2, size * 2.2f);
            using (SolidBrush penBrush = new(shape.BorderColor))
            {
                for (int i = 0; i < raster.Count; i++)
                {
                    if (!PixelVisibleForDash(i, shape.BorderStyle)) continue;
                    PointF q = map(new PointF(raster[i].X, raster[i].Y));
                    if (brushStyleBox.SelectedIndex == 0) g.FillEllipse(penBrush, q.X - size / 2, q.Y - size / 2, size, size);
                    else g.FillRectangle(penBrush, q.X - size / 2, q.Y - size / 2, size, size);
                }
            }
        }

        private void DrawShapeFill(Graphics g, ShapeObject shape, PointF[] points, bool forExport)
        {
            if (points.Length < 3) return;
            RectangleF bounds = GraphicsAlgorithms.GetBounds(points);
            int left = Math.Max(0, (int)Math.Floor(bounds.Left)), top = Math.Max(0, (int)Math.Floor(bounds.Top));
            int right = Math.Min(forExport ? pageW : canvas.Width, (int)Math.Ceiling(bounds.Right)), bottom = Math.Min(forExport ? pageH : canvas.Height, (int)Math.Ceiling(bounds.Bottom));
            if (right <= left || bottom <= top) return;
            // Scanline polygon filling: edge intersections are paired from left to right.
            using Bitmap layer = new(right - left, bottom - top, PixelFormat.Format32bppArgb);
            int[] buffer = new int[layer.Width * layer.Height];
            Color c1 = shape.FillColor, c2 = Color.FromArgb(shape.SecondaryFillArgb);
            for (int y = top; y < bottom; y++)
            {
                float scan = y + .5f; List<float> crossings = new();
                for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
                {
                    PointF a = points[j], b = points[i];
                    if ((a.Y <= scan && b.Y > scan) || (b.Y <= scan && a.Y > scan))
                        crossings.Add(a.X + (scan - a.Y) * (b.X - a.X) / (b.Y - a.Y));
                }
                crossings.Sort();
                for (int k = 0; k + 1 < crossings.Count; k += 2)
                {
                    int x0 = Math.Max(left, (int)Math.Ceiling(crossings[k]));
                    int x1 = Math.Min(right - 1, (int)Math.Floor(crossings[k + 1]));
                    for (int x = x0; x <= x1; x++)
                    {
                        float u = (x - left) / (float)Math.Max(1, right - left), v = (y - top) / (float)Math.Max(1, bottom - top);
                        bool second = false; Color pixel = c1;
                        switch (shape.FillMode)
                        {
                            case FillModeKind.LinearGradient: pixel = Blend(c1, c2, (u + v) * .5f); break;
                            case FillModeKind.RadialGradient: { float dx = (x - (left + right) / 2f) / Math.Max(1, (right - left) / 2f), dy = (y - (top + bottom) / 2f) / Math.Max(1, (bottom - top) / 2f); pixel = Blend(c1, c2, Math.Min(1, (float)Math.Sqrt(dx * dx + dy * dy))); break; }
                            case FillModeKind.Horizontal: second = y % 12 < 3; break;
                            case FillModeKind.Vertical: second = x % 12 < 3; break;
                            case FillModeKind.Cross: second = x % 12 < 3 || y % 12 < 3; break;
                            case FillModeKind.Diagonal: second = (x + y) % 14 < 3; break;
                            case FillModeKind.ZigZag: second = Math.Abs((x % 20) - 10 - (int)(5 * Math.Sin(y * .35))) < 2; break;
                            case FillModeKind.Hatch: second = (x + y) % 14 < 2 || (x - y + 14000) % 14 < 2; break;
                        }
                        if (second) pixel = c2;
                        buffer[(y - top) * layer.Width + (x - left)] = pixel.ToArgb();
                    }
                }
            }
            BitmapData data = layer.LockBits(new Rectangle(0, 0, layer.Width, layer.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            System.Runtime.InteropServices.Marshal.Copy(buffer, 0, data.Scan0, buffer.Length);
            layer.UnlockBits(data);
            g.DrawImageUnscaled(layer, left, top);
        }
        private Color Blend(Color a, Color b, float t)
        { t = Math.Max(0, Math.Min(1, t)); return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
        private void ChooseSecondaryFillColor()
        { using (ColorDialog d = new() { Color = secondaryFillColorButton.BackColor, FullOpen = true }) if (d.ShowDialog(this) == DialogResult.OK) { secondaryFillColorButton.BackColor = d.Color; if (selected.Count > 0) ApplyAppearance(null, EventArgs.Empty); } }
        private PointF SnapPoint(PointF p)
        { if (!snapGridBox.Checked) return p; float step = (float)gridSizeBox.Value; return new PointF((float)Math.Round(p.X / step) * step, (float)Math.Round(p.Y / step) * step); }

        private bool PixelVisibleForDash(int index, DashStyle style)
        {
            return style switch
            {
                DashStyle.Dash => index % 12 < 7,
                DashStyle.Dot => index % 5 < 2,
                DashStyle.DashDot => index % 16 < 8 || index % 16 == 11,
                _ => true
            };
        }

        private void DrawSelection(Graphics g, ShapeObject shape)
        {
            RectangleF r = RectangleFToScreen(shape.WorldBounds);
            r.Inflate(4, 4);
            using (Pen p = new(Color.FromArgb(35, 115, 215), 1)) { p.DashStyle = DashStyle.Dash; g.DrawRectangle(p, r); }
            using (SolidBrush b = new(Color.FromArgb(35, 115, 215)))
            {
                foreach (PointF h in ResizeHandlePoints(r)) g.FillRectangle(b, h.X - 4, h.Y - 4, 8, 8);
            }
            if (shape.Kind == "Polygon")
            {
                using (SolidBrush vertexBrush = new(Color.FromArgb(225, 105, 55)))
                    foreach (PointF vertex in shape.Points) { PointF q = ToScreen(shape.TransformPoint(vertex)); g.FillEllipse(vertexBrush, q.X - 4, q.Y - 4, 8, 8); }
            }
        }

        private bool TryInsertPolygonVertex(Point screen, PointF document, out int inserted)
        {
            inserted = -1; if (selected.Count != 1 || selected[0].Kind != "Polygon") return false;
            ShapeObject shape = selected[0]; float best = 11f; PointF projected = PointF.Empty;
            for (int i = 0; i < shape.Points.Count; i++)
            {
                PointF a = ToScreen(shape.TransformPoint(shape.Points[i])), b = ToScreen(shape.TransformPoint(shape.Points[(i + 1) % shape.Points.Count]));
                float vx = b.X - a.X, vy = b.Y - a.Y, den = vx * vx + vy * vy; float t = den < .001f ? 0 : Math.Max(0, Math.Min(1, ((screen.X - a.X) * vx + (screen.Y - a.Y) * vy) / den));
                PointF q = new(a.X + t * vx, a.Y + t * vy); float d = (float)Math.Sqrt(Math.Pow(q.X - screen.X, 2) + Math.Pow(q.Y - screen.Y, 2));
                if (d < best) { best = d; inserted = i + 1; projected = new PointF(shape.Points[i].X + (shape.Points[(i + 1) % shape.Points.Count].X - shape.Points[i].X) * t, shape.Points[i].Y + (shape.Points[(i + 1) % shape.Points.Count].Y - shape.Points[i].Y) * t); }
            }
            if (inserted < 0) return false; shape.Points.Insert(inserted, projected); return true;
        }

        private bool TryGetPolygonVertex(Point screen, out int vertexIndex)
        {
            vertexIndex = -1; if (selected.Count != 1 || selected[0].Kind != "Polygon") return false;
            float best = 10f; ShapeObject shape = selected[0];
            for (int i = 0; i < shape.Points.Count; i++) { PointF q = ToScreen(shape.TransformPoint(shape.Points[i])); float d = (float)Math.Sqrt(Math.Pow(q.X - screen.X, 2) + Math.Pow(q.Y - screen.Y, 2)); if (d < best) { best = d; vertexIndex = i; } }
            return vertexIndex >= 0;
        }

        private PointF[] ResizeHandlePoints(RectangleF r) => new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Top), new PointF(r.Left, r.Bottom), new PointF(r.Right, r.Bottom), new PointF(r.Left + r.Width / 2, r.Top), new PointF(r.Left + r.Width / 2, r.Bottom), new PointF(r.Left, r.Top + r.Height / 2), new PointF(r.Right, r.Top + r.Height / 2) };
        private bool TryGetResizeHandle(Point screen, out int handle)
        {
            handle = -1; if (selected.Count != 1) return false; RectangleF r = RectangleFToScreen(selected[0].WorldBounds); r.Inflate(4, 4);
            PointF[] pts = ResizeHandlePoints(r); for (int i = 0; i < pts.Length; i++) if (Math.Abs(pts[i].X - screen.X) <= 8 && Math.Abs(pts[i].Y - screen.Y) <= 8) { handle = i; return true; }
            return false;
        }

        private static bool KeepsSquare(ToolKind t) =>
            t is ToolKind.Circle or ToolKind.Square or ToolKind.ConcentricCircles || GraphicsAlgorithms.IsArcKind(t.ToString());

        private ShapeObject CreateShape(PointF end)
        {
            PointF a = anchor, b = end;
            if (KeepsSquare(currentTool))
            {
                float side = Math.Min(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                b = new PointF(a.X + Math.Sign(b.X - a.X) * side, a.Y + Math.Sign(b.Y - a.Y) * side);
            }
            var s = new ShapeObject
            {
                Kind = currentTool.ToString(),
                BorderArgb = borderColorValue(),
                FillArgb = fillColorValue(),
                BorderWidth = (float)widthBox.Value,
                Filled = fillBox.Checked,
                FillMode = (FillModeKind)Math.Max(0, fillModeBox.SelectedIndex),
                SecondaryFillArgb = secondaryFillColorButton.BackColor.ToArgb(),
                BorderStyle = SelectedDashStyle(),
                Algorithm = SelectedAlgorithm(GraphicsAlgorithms.IsArcKind(currentTool.ToString()) ? ToolKind.Circle : currentTool)
            };
            s.Points.Add(a); s.Points.Add(b);
            return s;
        }

        private int borderColorValue() => borderColorButton.BackColor.ToArgb();
        private int fillColorValue() => fillColorButton.BackColor.ToArgb();
        private DashStyle SelectedDashStyle() => lineStyleBox.SelectedIndex switch { 1 => DashStyle.Dash, 2 => DashStyle.Dot, 3 => DashStyle.DashDot, _ => DashStyle.Solid };
        private RasterAlgorithm SelectedAlgorithm(ToolKind tool)
        {
            if (tool == ToolKind.Circle || tool == ToolKind.ConcentricCircles) return circleAlgorithmBox.SelectedIndex == 1 ? RasterAlgorithm.BresenhamCircle : RasterAlgorithm.MidpointCircle;
            if (tool == ToolKind.Ellipse || tool == ToolKind.EllipsePattern) return RasterAlgorithm.MidpointEllipse;
            return lineAlgorithmBox.SelectedIndex == 0 ? RasterAlgorithm.DDA : RasterAlgorithm.Bresenham;
        }

        private void CanvasMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            canvas.Focus();
            PointF doc = SnapPoint(ToDocument(e.Location));
            anchor = doc; lastPointer = doc;
            if (currentTool == ToolKind.Select)
            {
                if (selected.Count == 1 && selected[0].Kind == "Polygon" && (ModifierKeys & Keys.Shift) != 0)
                { PushUndo(); if (TryInsertPolygonVertex(e.Location, doc, out editingVertex)) { canvas.Invalidate(); MarkDirty(); } return; }
                if (selected.Count == 1 && selected[0].Kind == "Polygon" && TryGetPolygonVertex(e.Location, out editingVertex))
                {
                    if ((ModifierKeys & Keys.Control) != 0 && selected[0].Points.Count > 3)
                    { PushUndo(); selected[0].Points.RemoveAt(editingVertex); editingVertex = -1; canvas.Invalidate(); MarkDirty(); return; }
                    PushUndo(); return;
                }
                if (selected.Count == 1 && TryGetResizeHandle(e.Location, out resizeHandle))
                { resizing = true; lastResizePointer = doc; PushUndo(); return; }
                ShapeObject hit = HitTest(doc);
                if (hit != null)
                {
                    if ((ModifierKeys & Keys.Control) == 0 && !selected.Contains(hit)) selected.Clear();
                    if (selected.Contains(hit) && (ModifierKeys & Keys.Control) != 0) selected.Remove(hit); else if (!selected.Contains(hit)) selected.Add(hit);
                    moving = selected.Contains(hit) && !hit.Locked;
                    if (moving) PushUndo();
                    RefreshSelectionInfo();
                    canvas.Invalidate();
                }
                else
                {
                    if ((ModifierKeys & Keys.Control) == 0) selected.Clear();
                    selectingRegion = true; selectionRectangle = new RectangleF(doc.X, doc.Y, 0, 0);
                }
            }
            else if (currentTool == ToolKind.ColorPicker)
            {
                try { using Bitmap pixel = new(1, 1); using (Graphics pg = Graphics.FromImage(pixel)) pg.CopyFromScreen(Cursor.Position, Point.Empty, new Size(1, 1)); fillColorButton.BackColor = pixel.GetPixel(0, 0); }
                catch { MessageBox.Show(this, "The screen color could not be sampled.", "Color picker", MessageBoxButtons.OK, MessageBoxIcon.Information); }
                SetTool(ToolKind.Select); return;
            }
            else if (currentTool == ToolKind.Eraser)
            {
                ShapeObject hit = HitTest(doc);
                if (hit != null) { PushUndo(); objects.Remove(hit); selected.Remove(hit); RefreshLayers(); canvas.Invalidate(); MarkDirty(); }
            }
            else if (currentTool == ToolKind.Text)
            {
                string text = PromptForText();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    PushUndo(); ShapeObject t = new() { Kind = "Text", Text = text, BorderArgb = borderColorValue(), BorderWidth = 2 }; t.Points.Add(doc); t.Points.Add(new PointF(doc.X + Math.Max(100, text.Length * 12), doc.Y + 40)); objects.Add(t); selected.Clear(); selected.Add(t); RefreshLayers(); canvas.Invalidate(); MarkDirty();
                }
            }
            else if (currentTool == ToolKind.Polygon)
            {
                if (!polygonDrawing)
                {
                    preview = CreateShape(doc); preview.Kind = "Polygon"; preview.Points.Clear(); preview.Points.Add(doc); preview.Points.Add(doc);
                    polygonDrawing = true; drawing = true;
                }
                else
                {
                    preview.Points[preview.Points.Count - 1] = doc;
                    if (e.Clicks >= 2) finishPolygon = true;
                    else preview.Points.Add(doc);
                }
                canvas.Invalidate();
            }
            else
            {
                drawing = true; preview = CreateShape(doc);
                if (currentTool == ToolKind.Pencil) { preview.Kind = "Pencil"; preview.Points.Clear(); preview.Points.Add(doc); }
            }
        }

        private void CanvasMouseMove(object sender, MouseEventArgs e)
        {
            PointF doc = SnapPoint(ToDocument(e.Location));
            if (editingVertex >= 0 && selected.Count == 1 && selected[0].Kind == "Polygon")
            {
                ShapeObject poly = selected[0]; float det = poly.M11 * poly.M22 - poly.M12 * poly.M21;
                if (Math.Abs(det) > .0001f) { float qx = doc.X - poly.Dx, qy = doc.Y - poly.Dy; poly.Points[editingVertex] = new PointF((poly.M22 * qx - poly.M21 * qy) / det, (-poly.M12 * qx + poly.M11 * qy) / det); canvas.Invalidate(); }
            }
            else if (resizing && selected.Count == 1)
            {
                ShapeObject target = selected[0]; RectangleF b = target.WorldBounds;
                float dx = doc.X - lastResizePointer.X, dy = doc.Y - lastResizePointer.Y;
                float sxSign = (resizeHandle == 0 || resizeHandle == 2 || resizeHandle == 6) ? -1 : (resizeHandle == 1 || resizeHandle == 3 || resizeHandle == 7 ? 1 : 0);
                float sySign = (resizeHandle == 0 || resizeHandle == 1 || resizeHandle == 4) ? -1 : (resizeHandle == 2 || resizeHandle == 3 || resizeHandle == 5 ? 1 : 0);
                float fx = sxSign == 0 ? 1 : Math.Max(.03f, 1 + dx * sxSign / Math.Max(1, b.Width));
                float fy = sySign == 0 ? 1 : Math.Max(.03f, 1 + dy * sySign / Math.Max(1, b.Height));
                target.Scale(fx, fy); lastResizePointer = doc; canvas.Invalidate();
            }
            else if (polygonDrawing && preview != null)
            {
                preview.Points[preview.Points.Count - 1] = doc; canvas.Invalidate();
            }
            else if (drawing && preview != null)
            {
                if (currentTool == ToolKind.Pencil) preview.Points.Add(doc);
                else if (preview.Points.Count >= 2)
                {
                    if (KeepsSquare(currentTool))
                    {
                        float side = Math.Min(Math.Abs(doc.X - anchor.X), Math.Abs(doc.Y - anchor.Y));
                        preview.Points[1] = new PointF(anchor.X + Math.Sign(doc.X - anchor.X) * side, anchor.Y + Math.Sign(doc.Y - anchor.Y) * side);
                    }
                    else preview.Points[1] = doc;
                }
                canvas.Invalidate();
            }
            else if (moving && selected.Count > 0)
            {
                float dx = doc.X - lastPointer.X, dy = doc.Y - lastPointer.Y;
                foreach (ShapeObject o in selected) o.Translate(dx, dy);
                lastPointer = doc; canvas.Invalidate();
            }
            else if (selectingRegion)
            {
                selectionRectangle = RectangleF.FromLTRB(Math.Min(anchor.X, doc.X), Math.Min(anchor.Y, doc.Y), Math.Max(anchor.X, doc.X), Math.Max(anchor.Y, doc.Y)); canvas.Invalidate();
            }
            mouseDoc = doc; UpdateStatus();
        }

        private void CanvasMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            PointF doc = SnapPoint(ToDocument(e.Location));
            if (editingVertex >= 0) { editingVertex = -1; MarkDirty(); canvas.Invalidate(); return; }
            if (resizing) { resizing = false; resizeHandle = -1; MarkDirty(); canvas.Invalidate(); return; }
            if (polygonDrawing)
            {
                if (finishPolygon && preview != null && preview.Points.Count >= 4)
                {
                    preview.Points.RemoveAt(preview.Points.Count - 1); PushUndo(); objects.Add(preview); selected.Clear(); selected.Add(preview);
                    preview = null; polygonDrawing = false; finishPolygon = false; drawing = false; MarkDirty(); RefreshLayers();
                }
                canvas.Invalidate(); return;
            }
            if (drawing && preview != null)
            {
                if (preview.Kind != "Pencil" && preview.Points.Count >= 2)
                {
                    if (KeepsSquare(currentTool))
                    {
                        float side = Math.Min(Math.Abs(doc.X - anchor.X), Math.Abs(doc.Y - anchor.Y));
                        preview.Points[1] = new PointF(anchor.X + Math.Sign(doc.X - anchor.X) * side, anchor.Y + Math.Sign(doc.Y - anchor.Y) * side);
                    }
                    else preview.Points[1] = doc;
                }
                if (preview.Kind == "Pencil" && preview.Points.Count < 2) preview = null;
                if (preview != null && preview.Points.Count > 0)
                {
                    PushUndo(); objects.Add(preview); selected.Clear(); selected.Add(preview);
                    if (symmetryBox.Checked) { ShapeObject mirror = preview.Clone(); mirror.ApplyAffine(-1, 0, 0, 1, pageW, 0); objects.Add(mirror); selected.Add(mirror); }
                    MarkDirty(); RefreshLayers();
                }
                preview = null; drawing = false;
            }
            if (moving) { moving = false; MarkDirty(); }
            if (selectingRegion)
            {
                foreach (ShapeObject o in objects)
                    if (o.Visible && selectionRectangle.IntersectsWith(o.WorldBounds) && !selected.Contains(o)) selected.Add(o);
                selectingRegion = false;
                RefreshSelectionInfo();
            }
            canvas.Invalidate(); RefreshLayers();
        }

        private void CanvasMouseWheel(object sender, MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Control) != 0) SetZoom(zoom * (e.Delta > 0 ? 1.1f : 1 / 1.1f));
        }

        private ShapeObject HitTest(PointF p)
        {
            for (int i = objects.Count - 1; i >= 0; i--)
            {
                ShapeObject o = objects[i]; if (!o.Visible || o.Locked) continue;
                RectangleF r = o.WorldBounds; r.Inflate(7 / zoom, 7 / zoom);
                if (r.Contains(p)) return o;
            }
            return null;
        }

        private void ApplyAppearance(object sender, EventArgs e)
        {
            if (selected.Count == 0) { MessageBox.Show(this, "Select an object first.", "Properties", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            PushUndo();
            foreach (ShapeObject o in selected) { o.BorderArgb = borderColorValue(); o.FillArgb = fillColorValue(); o.Filled = fillBox.Checked; o.FillMode = (FillModeKind)Math.Max(0, fillModeBox.SelectedIndex); o.SecondaryFillArgb = secondaryFillColorButton.BackColor.ToArgb(); o.BorderWidth = (float)widthBox.Value; o.BorderStyle = SelectedDashStyle(); }
            canvas.Invalidate(); MarkDirty();
        }

        private void ChooseColor(bool border)
        {
            Button button = border ? borderColorButton : fillColorButton;
            using (ColorDialog d = new() { Color = button.BackColor, FullOpen = true })
                if (d.ShowDialog(this) == DialogResult.OK) { button.BackColor = d.Color; if (selected.Count > 0) ApplyAppearance(null, EventArgs.Empty); }
        }

        private void ApplyToSelection(Action<ShapeObject> operation)
        {
            if (selected.Count == 0) { MessageBox.Show(this, "Select an object first."); return; }
            PushUndo(); foreach (ShapeObject o in selected) operation(o); canvas.Invalidate(); RefreshLayers(); MarkDirty();
        }

        private void PushUndo()
        {
            undo.Push(objects.Select(o => o.Clone()).ToList());
            if (undo.Count > 80) { var keep = undo.Reverse().Take(80).ToArray(); undo.Clear(); foreach (var x in keep) undo.Push(x); }
            redo.Clear();
        }

        private void UndoAction(object sender, EventArgs e)
        {
            if (undo.Count == 0) return; redo.Push(objects.Select(o => o.Clone()).ToList()); objects.Clear(); objects.AddRange(undo.Pop()); selected.Clear(); RefreshLayers(); canvas.Invalidate(); MarkDirty();
        }
        private void RedoAction(object sender, EventArgs e)
        {
            if (redo.Count == 0) return; undo.Push(objects.Select(o => o.Clone()).ToList()); objects.Clear(); objects.AddRange(redo.Pop()); selected.Clear(); RefreshLayers(); canvas.Invalidate(); MarkDirty();
        }
        private void CopyAction(object sender, EventArgs e) { if (selected.Count > 0) clipboard = selected[0].Clone(); }
        private void CutAction(object sender, EventArgs e) { if (selected.Count == 0) return; CopyAction(sender, e); DeleteAction(sender, e); }
        private void PasteAction(object sender, EventArgs e)
        {
            if (clipboard == null) return; PushUndo(); ShapeObject c = clipboard.Clone(); c.Translate(20, 20); objects.Add(c); selected.Clear(); selected.Add(c); RefreshLayers(); canvas.Invalidate(); MarkDirty();
        }
        private void DuplicateAction(object sender, EventArgs e) => PasteAction(sender, e);
        private void DeleteAction(object sender, EventArgs e)
        {
            if (selected.Count == 0) return;
            if (MessageBox.Show(this, $"Delete {selected.Count} selected object(s)?", "Confirm delete", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            PushUndo(); foreach (ShapeObject o in selected) objects.Remove(o); selected.Clear(); RefreshLayers(); canvas.Invalidate(); MarkDirty();
        }
        private void SelectAllAction(object sender, EventArgs e) { selected.Clear(); selected.AddRange(objects.Where(o => o.Visible)); RefreshSelectionInfo(); canvas.Invalidate(); }

        private void RefreshLayers()
        {
            if (layerList.IsDisposed) return;
            layerList.BeginUpdate(); layerList.Items.Clear();
            for (int i = objects.Count - 1; i >= 0; i--)
            {
                ShapeObject o = objects[i]; string prefix = o.Visible ? "" : "[Hidden] "; if (o.Locked) prefix += "[Locked] ";
                layerList.Items.Add($"{prefix}{o.Kind} #{i + 1}");
            }
            layerList.EndUpdate(); UpdateStatus();
            if (selected.Count > 0) selectionLabel.Text = $"{selected.Count} object(s) selected"; else selectionLabel.Text = "No object selected";
        }
        private void RefreshSelectionInfo() { RefreshLayers(); }
        private void LayerListChanged(object sender, EventArgs e)
        {
            if (layerList.SelectedIndex < 0) return; int index = objects.Count - 1 - layerList.SelectedIndex; if (index >= 0 && index < objects.Count) { selected.Clear(); selected.Add(objects[index]); selectionLabel.Text = $"{objects[index].Kind} selected"; canvas.Invalidate(); }
        }
        private void ChangeZOrder(bool front)
        {
            if (selected.Count == 0) return; PushUndo(); foreach (ShapeObject o in selected) { objects.Remove(o); if (front) objects.Add(o); else objects.Insert(0, o); }
            RefreshLayers(); canvas.Invalidate(); MarkDirty();
        }
        private void ToggleVisibility() { if (selected.Count == 0) return; PushUndo(); foreach (var o in selected) o.Visible = !o.Visible; RefreshLayers(); canvas.Invalidate(); MarkDirty(); }
        private void ToggleLock() { if (selected.Count == 0) return; PushUndo(); foreach (var o in selected) o.Locked = !o.Locked; RefreshLayers(); canvas.Invalidate(); MarkDirty(); }

        private void SetZoom(float value)
        {
            zoom = Math.Max(.25f, Math.Min(4f, value));
            if (zoomBox != null && zoomBox.Value != (decimal)Math.Round(zoom * 100)) zoomBox.Value = (decimal)Math.Round(zoom * 100);
            ResizePage();
            UpdateStatus();
        }

        private void FitCanvas()
        {
            if (canvasHost.ClientSize.Width < 100 || canvasHost.ClientSize.Height < 100) return;
            float fit = Math.Min((canvasHost.ClientSize.Width - 24f) / pageW, (canvasHost.ClientSize.Height - 24f) / pageH);
            SetZoom(Math.Max(.25f, Math.Min(4f, fit)));
        }

        private void NewDocument(object sender, EventArgs e)
        {
            if (!ConfirmDiscard()) return; objects.Clear(); selected.Clear(); undo.Clear(); redo.Clear(); currentFile = ""; documentDirty = false; RefreshLayers(); canvas.Invalidate(); UpdateTitle();
        }
        private bool ConfirmDiscard()
        {
            if (!documentDirty) return true;
            DialogResult r = MessageBox.Show(this, "Save changes to the current drawing?", "Unsaved changes", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (r == DialogResult.Cancel) return false; if (r == DialogResult.Yes) { SaveDocument(this, EventArgs.Empty); return !documentDirty; }
            return true;
        }
        private void SaveDocument(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(currentFile)) { SaveAsDocument(sender, e); return; }
            try { EditorDocument doc = new() { CanvasWidth = pageW, CanvasHeight = pageH, Objects = objects.Select(o => o.Clone()).ToList() }; File.WriteAllText(currentFile, JsonSerializer.Serialize(doc, JsonOptions)); documentDirty = false; UpdateTitle(); }
            catch (Exception ex) { MessageBox.Show(this, "Could not save the drawing.\n" + ex.Message, "Save error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
        private void SaveAsDocument(object sender, EventArgs e)
        {
            using SaveFileDialog d = new() { Filter = "Graphics Editor File (*.gef)|*.gef|JSON file (*.json)|*.json", DefaultExt = "gef", AddExtension = true, FileName = "Drawing.gef" };
            if (d.ShowDialog(this) == DialogResult.OK) { currentFile = d.FileName; SaveDocument(sender, e); }
        }
        private void OpenDocument(object sender, EventArgs e)
        {
            if (!ConfirmDiscard()) return;
            using OpenFileDialog d = new() { Filter = "Graphics Editor File (*.gef;*.json)|*.gef;*.json|All files (*.*)|*.*" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try { EditorDocument doc = JsonSerializer.Deserialize<EditorDocument>(File.ReadAllText(d.FileName), JsonOptions); objects.Clear(); objects.AddRange(doc?.Objects ?? new List<ShapeObject>()); selected.Clear(); currentFile = d.FileName; documentDirty = false; RefreshLayers(); canvas.Invalidate(); UpdateTitle(); }
            catch (Exception ex) { MessageBox.Show(this, "Could not open this drawing.\n" + ex.Message, "Open error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
        private void ExportImage(object sender, EventArgs e)
        {
            using SaveFileDialog d = new() { Filter = "PNG image (*.png)|*.png|JPEG image (*.jpg)|*.jpg|Bitmap image (*.bmp)|*.bmp|TIFF image (*.tiff)|*.tiff", DefaultExt = "png", AddExtension = true, FileName = "Artwork.png" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                using Bitmap bmp = new(pageW, pageH); using Graphics g = Graphics.FromImage(bmp); g.Clear(Color.White);
                foreach (ShapeObject o in objects) DrawShape(g, o, true);
                ImageFormat format = Path.GetExtension(d.FileName).ToLowerInvariant() switch { ".jpg" => ImageFormat.Jpeg, ".bmp" => ImageFormat.Bmp, ".tif" or ".tiff" => ImageFormat.Tiff, _ => ImageFormat.Png };
                bmp.Save(d.FileName, format);
            }
            catch (Exception ex) { MessageBox.Show(this, "Export failed.\n" + ex.Message); }
        }
        private void ImportImage(object sender, EventArgs e)
        {
            using OpenFileDialog d = new() { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff" }; if (d.ShowDialog(this) != DialogResult.OK) return;
            try { using Image img = Image.FromFile(d.FileName); byte[] bytes = File.ReadAllBytes(d.FileName); PushUndo(); ShapeObject o = new() { Kind = "Image", ImageBase64 = Convert.ToBase64String(bytes) }; o.Points.Add(new PointF(80, 80)); o.Points.Add(new PointF(80 + img.Width, 80 + img.Height)); objects.Add(o); selected.Clear(); selected.Add(o); RefreshLayers(); canvas.Invalidate(); MarkDirty(); }
            catch (Exception ex) { MessageBox.Show(this, "Could not import image.\n" + ex.Message); }
        }

        private void StartMoveAnimation(object sender, EventArgs e) { StartAnimation("move"); }
        private void StartRotateAnimation(object sender, EventArgs e) { StartAnimation("rotate"); }
        private void StartScaleAnimation(object sender, EventArgs e) { StartAnimation("scale"); }
        private void StartPathAnimation(object sender, EventArgs e) { StartAnimation("path"); }
        private void StartAnimation(string mode)
        {
            if (selected.Count == 0) { MessageBox.Show(this, "Select an object before starting animation."); return; }
            PushUndo(); animationMode = mode; animationDirection = 1; animationTickCount = 0; animationTimer.Start();
        }
        private void PauseAnimation(object sender, EventArgs e) { if (animationTimer.Enabled) animationTimer.Stop(); else if (!string.IsNullOrEmpty(animationMode)) animationTimer.Start(); }
        private void StopAnimation(object sender, EventArgs e) { animationTimer.Stop(); animationMode = ""; }
        private void AnimationTick(object sender, EventArgs e)
        {
            foreach (ShapeObject o in selected)
            {
                if (animationMode == "move") { o.Translate(2 * animationDirection, 0); if (o.WorldBounds.Right > pageW - 20 || o.WorldBounds.Left < 20) animationDirection *= -1; }
                else if (animationMode == "rotate") o.Rotate(2);
                else if (animationMode == "scale") o.Scale(1.01f, 1.01f);
                else if (animationMode == "path") { animationTickCount++; double a = animationTickCount * .035; float nx = pageW / 2f + (float)Math.Cos(a) * 300, ny = pageH / 2f + (float)Math.Sin(a) * 180; PointF c = o.Center; o.Translate(nx - c.X, ny - c.Y); }
            }
            canvas.Invalidate(); MarkDirty();
        }

        private void EditorKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { preview = null; drawing = false; selectingRegion = false; resizing = false; editingVertex = -1; polygonDrawing = false; finishPolygon = false; canvas.Invalidate(); e.Handled = true; return; }
            if (e.KeyCode == Keys.Enter && polygonDrawing && preview != null && preview.Points.Count >= 4)
            { preview.Points.RemoveAt(preview.Points.Count - 1); PushUndo(); objects.Add(preview); selected.Clear(); selected.Add(preview); preview = null; polygonDrawing = false; finishPolygon = false; drawing = false; RefreshLayers(); MarkDirty(); canvas.Invalidate(); e.Handled = true; return; }
            if (selected.Count == 0) return;
            float step = e.Shift ? 10 : 1;
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right || e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                PushUndo(); float dx = e.KeyCode == Keys.Left ? -step : e.KeyCode == Keys.Right ? step : 0; float dy = e.KeyCode == Keys.Up ? -step : e.KeyCode == Keys.Down ? step : 0;
                foreach (var o in selected) o.Translate(dx, dy); canvas.Invalidate(); MarkDirty(); e.Handled = true;
            }
        }
        private void ToggleFullScreen()
        {
            if (!fullScreen) { previousWindowState = WindowState; previousBorderStyle = FormBorderStyle; FormBorderStyle = FormBorderStyle.None; WindowState = FormWindowState.Maximized; fullScreen = true; }
            else { FormBorderStyle = previousBorderStyle; WindowState = previousWindowState; fullScreen = false; }
        }
        private void ShowGuide(object sender, EventArgs e)
        {
            MessageBox.Show(this,
                "DRAWING\nChoose a tool on the ribbon, then click and drag on the white page. Use the Color picker to sample a screen pixel. Snap to grid and mirror drawing are available in Workspace properties.\n\nALGORITHMS\nLines: DDA or Bresenham. Circles: Midpoint or Bresenham. Ellipses: Midpoint Ellipse.\n\nSELECTION\nChoose Select and click an object. Ctrl-click adds/removes objects. Drag on empty space to select a region. Drag a selected object to move it.\n\nTRANSFORMATIONS\nUse the Properties panel for rotation, scaling, reflection and shearing. Arrow keys move selected objects; hold Shift for larger steps.\n\nFILES\nSave native .gef documents and export PNG, JPEG, BMP or TIFF images.",
                "Graphics Editor User Guide", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        private void EditorFormClosing(object sender, FormClosingEventArgs e) { if (!ConfirmDiscard()) e.Cancel = true; }
        private void MarkDirty() { documentDirty = true; UpdateTitle(); }
        private void UpdateTitle() { Text = (documentDirty ? "*" : "") + (string.IsNullOrEmpty(currentFile) ? "Untitled" : Path.GetFileName(currentFile)) + " - Graphics Editor – " + TeamName; }

        private string PromptForText()
        {
            using Form f = new() { Text = "Insert text", Width = 380, Height = 160, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false };
            TextBox input = new() { Left = 12, Top = 15, Width = 340 }; Button ok = new() { Text = "OK", DialogResult = DialogResult.OK, Left = 190, Top = 55, Width = 75 }; Button cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 277, Top = 55, Width = 75 }; f.Controls.Add(input); f.Controls.Add(ok); f.Controls.Add(cancel); f.AcceptButton = ok; f.CancelButton = cancel;
            return f.ShowDialog(this) == DialogResult.OK ? input.Text : "";
        }

        private void UpdateStatus() { statusLabel.Text = $"Tool: {Nice(currentTool)}     |     Coordinates: {mouseDoc.X:0}, {mouseDoc.Y:0}     |     Zoom: {zoom * 100:0}%     |     Shapes: {objects.Count}"; }
    }
}