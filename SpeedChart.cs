using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace AIPanel;

/// <summary>A small dependency-free line chart used by the information page.</summary>
public sealed class SpeedChart : FrameworkElement
{
    private double[] _values = Array.Empty<double>();

    public string EmptyText { get; set; } = "等待生成任务…";

    public string AxisUnit { get; set; } = "tok/s";

    public double? FixedMax { get; set; }

    public void SetValues(IReadOnlyList<double> values)
    {
        _values = values.ToArray();
        InvalidateVisual();
    }

    public void Clear()
    {
        _values = Array.Empty<double>();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 0 || height <= 0)
            return;

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var chartBg = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1C));
        var chartBorder = new SolidColorBrush(Color.FromRgb(0x36, 0x36, 0x36));
        var gridBrush = new SolidColorBrush(Color.FromRgb(0x3B, 0x3B, 0x3B));
        var textBrush = new SolidColorBrush(Color.FromRgb(0x9B, 0x9B, 0x9B));
        var accent = new SolidColorBrush(Color.FromRgb(0x60, 0xCD, 0xFF));

        var bgRect = new Rect(0, 0, width, height);
        dc.DrawRoundedRectangle(chartBg, new Pen(chartBorder, 1), bgRect, 7, 7);

        const double left = 46;
        const double top = 14;
        const double right = 12;
        const double bottom = 24;
        double plotW = Math.Max(1, width - left - right);
        double plotH = Math.Max(1, height - top - bottom);

        double dataMax = _values.Length == 0 ? 0 : _values.Max();
        double axisMax = FixedMax.HasValue && FixedMax.Value > 0
            ? FixedMax.Value
            : NiceMax(dataMax * 1.15);
        if (axisMax <= 0)
            axisMax = 1;

        // Horizontal grid and Y-axis labels.
        var labelTypeface = new Typeface("Segoe UI");
        for (int i = 0; i <= 4; i++)
        {
            double fraction = i / 4.0;
            double y = top + plotH - plotH * fraction;
            dc.DrawLine(new Pen(gridBrush, 1), new Point(left, y), new Point(left + plotW, y));

            string label = (axisMax * fraction).ToString(axisMax >= 100 ? "0" : "0.#", CultureInfo.InvariantCulture);
            var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                labelTypeface, 10.5, textBrush, dpi);
            dc.DrawText(ft, new Point(left - 7 - ft.Width, y - ft.Height / 2));
        }

        // Axis unit / empty text.
        if (_values.Length < 2 || dataMax <= 0.0001)
        {
            var empty = new FormattedText(EmptyText, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"), 12, textBrush, dpi);
            dc.DrawText(empty, new Point(left + (plotW - empty.Width) / 2, top + (plotH - empty.Height) / 2));
        }

        if (_values.Length >= 2)
        {
            int count = _values.Length;
            double xStep = count > 1 ? plotW / (count - 1) : plotW;
            var points = new List<Point>(count);
            for (int i = 0; i < count; i++)
            {
                double value = Math.Max(0, _values[i]);
                double y = top + plotH - Math.Min(1, value / axisMax) * plotH;
                points.Add(new Point(left + i * xStep, y));
            }

            // Soft area under the curve.
            var area = new StreamGeometry();
            using (var ctx = area.Open())
            {
                ctx.BeginFigure(new Point(points[0].X, top + plotH), true, true);
                foreach (var p in points)
                    ctx.LineTo(p, true, true);
                ctx.LineTo(new Point(points[^1].X, top + plotH), true, true);
            }
            area.Freeze();
            var fill = new LinearGradientBrush(
                Color.FromArgb(70, 0x60, 0xCD, 0xFF),
                Color.FromArgb(0, 0x60, 0xCD, 0xFF),
                new Point(0, 0), new Point(0, 1));
            dc.DrawGeometry(fill, null, area);

            var line = new StreamGeometry();
            using (var ctx = line.Open())
            {
                ctx.BeginFigure(points[0], false, false);
                foreach (var p in points.Skip(1))
                    ctx.LineTo(p, true, true);
            }
            line.Freeze();
            var pen = new Pen(accent, 2.2)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            dc.DrawGeometry(null, pen, line);

            var last = points[^1];
            dc.DrawEllipse(accent, null, last, 3.2, 3.2);
        }

        // X axis captions.
        var leftCap = new FormattedText("过去 2 分钟", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            labelTypeface, 10.5, textBrush, dpi);
        var rightCap = new FormattedText("现在", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            labelTypeface, 10.5, textBrush, dpi);
        dc.DrawText(leftCap, new Point(left, height - bottom + 4));
        dc.DrawText(rightCap, new Point(left + plotW - rightCap.Width, height - bottom + 4));

    }

    private static double NiceMax(double value)
    {
        if (value <= 0)
            return 1;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(value)));
        double norm = value / magnitude;
        double nice = norm <= 1 ? 1 : norm <= 2 ? 2 : norm <= 2.5 ? 2.5 : norm <= 5 ? 5 : 10;
        return nice * magnitude;
    }
}
