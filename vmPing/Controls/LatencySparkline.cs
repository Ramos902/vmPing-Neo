using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using vmPing.Probes;

namespace vmPing.Controls
{
    /// <summary>
    /// Lightweight real-time latency sparkline rendered directly with WPF vector primitives.
    /// Shows reply latency trends, soft area fill, latest value dot, and timeout loss markers.
    /// </summary>
    public class LatencySparkline : FrameworkElement
    {
        public static readonly DependencyProperty StatisticsProperty =
            DependencyProperty.Register(
                nameof(Statistics),
                typeof(PingStatistics),
                typeof(LatencySparkline),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnStatisticsChanged));

        public static readonly DependencyProperty StrokeBrushProperty =
            DependencyProperty.Register(
                nameof(StrokeBrush),
                typeof(Brush),
                typeof(LatencySparkline),
                new FrameworkPropertyMetadata(Brushes.MediumSeaGreen, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty TimeoutBrushProperty =
            DependencyProperty.Register(
                nameof(TimeoutBrush),
                typeof(Brush),
                typeof(LatencySparkline),
                new FrameworkPropertyMetadata(Brushes.IndianRed, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty GridLineBrushProperty =
            DependencyProperty.Register(
                nameof(GridLineBrush),
                typeof(Brush),
                typeof(LatencySparkline),
                new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty LabelBrushProperty =
            DependencyProperty.Register(
                nameof(LabelBrush),
                typeof(Brush),
                typeof(LatencySparkline),
                new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ZoomScaleProperty =
            DependencyProperty.Register(
                nameof(ZoomScale),
                typeof(double),
                typeof(LatencySparkline),
                new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public PingStatistics Statistics
        {
            get => (PingStatistics)GetValue(StatisticsProperty);
            set => SetValue(StatisticsProperty, value);
        }

        public Brush StrokeBrush
        {
            get => (Brush)GetValue(StrokeBrushProperty);
            set => SetValue(StrokeBrushProperty, value);
        }

        public Brush TimeoutBrush
        {
            get => (Brush)GetValue(TimeoutBrushProperty);
            set => SetValue(TimeoutBrushProperty, value);
        }

        public Brush GridLineBrush
        {
            get => (Brush)GetValue(GridLineBrushProperty);
            set => SetValue(GridLineBrushProperty, value);
        }

        public Brush LabelBrush
        {
            get => (Brush)GetValue(LabelBrushProperty);
            set => SetValue(LabelBrushProperty, value);
        }

        public double ZoomScale
        {
            get => (double)GetValue(ZoomScaleProperty);
            set => SetValue(ZoomScaleProperty, value);
        }

        private PingStatistics _subscribedStatistics;

        public LatencySparkline()
        {
            SnapsToDevicePixels = true;
            ClipToBounds = true;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            Attach(Statistics);
            InvalidateVisual();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            Detach();
        }

        private static void OnStatisticsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            LatencySparkline control = (LatencySparkline)d;
            control.Detach();
            if (control.IsLoaded)
            {
                control.Attach(e.NewValue as PingStatistics);
            }
            control.InvalidateVisual();
        }

        private void Attach(PingStatistics stats)
        {
            if (stats == null || ReferenceEquals(_subscribedStatistics, stats))
            {
                return;
            }

            Detach();
            _subscribedStatistics = stats;
            _subscribedStatistics.HistoryChanged += OnHistoryChanged;
        }

        private void Detach()
        {
            if (_subscribedStatistics != null)
            {
                _subscribedStatistics.HistoryChanged -= OnHistoryChanged;
                _subscribedStatistics = null;
            }
        }

        private void OnHistoryChanged(object sender, EventArgs e)
        {
            if (Dispatcher.CheckAccess())
            {
                InvalidateVisual();
            }
            else
            {
                Dispatcher.BeginInvoke(new Action(InvalidateVisual));
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);

            double width = ActualWidth;
            double height = ActualHeight;
            if (width <= 6 || height <= 6)
            {
                return;
            }

            const double padX = 4;
            double padTop = height < 26 ? 3 : 5;
            double padBottom = height < 26 ? 3 : 4;
            double plotWidth = width - padX * 2;
            double plotHeight = height - padTop - padBottom;
            if (plotWidth <= 2 || plotHeight <= 2)
            {
                return;
            }

            // Subtle horizontal reference grid lines (extra quartiles when chart is tall).
            Brush gridBrush = GridLineBrush ?? Brushes.Gray;
            Pen gridPen = new Pen(gridBrush, 1)
            {
                DashStyle = new DashStyle(new double[] { 2, 4 }, 0)
            };
            gridPen.Freeze();
            double midY = padTop + plotHeight * 0.5;
            dc.DrawLine(gridPen, new Point(padX, midY), new Point(width - padX, midY));
            if (plotHeight >= 76)
            {
                double q1Y = padTop + plotHeight * 0.25;
                double q3Y = padTop + plotHeight * 0.75;
                dc.DrawLine(gridPen, new Point(padX, q1Y), new Point(width - padX, q1Y));
                dc.DrawLine(gridPen, new Point(padX, q3Y), new Point(width - padX, q3Y));
            }

            long[] samples = Statistics?.GetLatencySamplesSnapshot();
            if (samples == null || samples.Length == 0)
            {
                return;
            }

            long maxVal = 0;
            bool hasValid = false;
            for (int i = 0; i < samples.Length; i++)
            {
                if (samples[i] >= 0)
                {
                    hasValid = true;
                    if (samples[i] > maxVal)
                    {
                        maxVal = samples[i];
                    }
                }
            }

            // Use a minimum scale so low-latency replies stay smooth near the lower third.
            double scaleMax = Math.Max(10.0, maxVal * 1.15);
            int slotCount = Math.Max(PingStatistics.MaxLatencySamples, samples.Length);
            double stepX = slotCount > 1 ? plotWidth / (slotCount - 1) : plotWidth;
            int startOffset = slotCount - samples.Length;

            double zoom = Math.Clamp(ZoomScale, 0.75, 1.8);
            Brush strokeBrush = StrokeBrush ?? Brushes.MediumSeaGreen;
            Color strokeColor = strokeBrush is SolidColorBrush scb ? scb.Color : Colors.MediumSeaGreen;

            Pen linePen = new Pen(strokeBrush, 1.8 * Math.Clamp(zoom, 0.85, 1.5))
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            linePen.Freeze();

            LinearGradientBrush areaBrush = new LinearGradientBrush(
                Color.FromArgb(72, strokeColor.R, strokeColor.G, strokeColor.B),
                Color.FromArgb(4, strokeColor.R, strokeColor.G, strokeColor.B),
                new Point(0, 0),
                new Point(0, 1));
            areaBrush.Freeze();

            Brush timeoutBrush = TimeoutBrush ?? Brushes.IndianRed;
            Pen timeoutPen = new Pen(timeoutBrush, 2.0 * Math.Clamp(zoom, 0.85, 1.5))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            timeoutPen.Freeze();

            double baselineY = padTop + plotHeight;
            Point? lastValidPoint = null;

            // Build line and area segments, breaking cleanly across timeouts.
            StreamGeometry lineGeometry = new StreamGeometry();
            StreamGeometry fillGeometry = new StreamGeometry();

            using (StreamGeometryContext lineCtx = lineGeometry.Open())
            using (StreamGeometryContext fillCtx = fillGeometry.Open())
            {
                bool inSegment = false;
                double segmentLastX = padX;

                for (int i = 0; i < samples.Length; i++)
                {
                    double x = padX + (startOffset + i) * stepX;
                    long sample = samples[i];

                    if (sample < 0)
                    {
                        if (inSegment)
                        {
                            fillCtx.LineTo(new Point(segmentLastX, baselineY), false, false);
                            inSegment = false;
                        }

                        // Draw a small vertical tick at the bottom for each timeout/loss.
                        double tickHeight = Math.Min(8.0, plotHeight * 0.35);
                        dc.DrawLine(timeoutPen, new Point(x, baselineY), new Point(x, baselineY - tickHeight));
                        continue;
                    }

                    double normalized = Math.Min(1.0, sample / scaleMax);
                    double y = baselineY - (normalized * plotHeight);
                    Point pt = new Point(x, y);
                    lastValidPoint = pt;

                    if (!inSegment)
                    {
                        lineCtx.BeginFigure(pt, false, false);
                        fillCtx.BeginFigure(new Point(x, baselineY), true, true);
                        fillCtx.LineTo(pt, false, false);
                        inSegment = true;
                    }
                    else
                    {
                        lineCtx.LineTo(pt, true, true);
                        fillCtx.LineTo(pt, false, false);
                    }

                    segmentLastX = x;
                }

                if (inSegment)
                {
                    fillCtx.LineTo(new Point(segmentLastX, baselineY), false, false);
                }
            }

            lineGeometry.Freeze();
            fillGeometry.Freeze();

            if (hasValid)
            {
                dc.DrawGeometry(areaBrush, null, fillGeometry);
                dc.DrawGeometry(null, linePen, lineGeometry);

                if (lastValidPoint.HasValue)
                {
                    // Soft halo + crisp dot on the latest valid reply.
                    double dotScale = Math.Clamp(zoom, 0.85, 1.45);
                    SolidColorBrush haloBrush = new SolidColorBrush(Color.FromArgb(70, strokeColor.R, strokeColor.G, strokeColor.B));
                    haloBrush.Freeze();
                    dc.DrawEllipse(haloBrush, null, lastValidPoint.Value, 4.5 * dotScale, 4.5 * dotScale);
                    dc.DrawEllipse(strokeBrush, null, lastValidPoint.Value, 2.4 * dotScale, 2.4 * dotScale);
                }

                // Subtle peak label in the top-right corner when height allows.
                if (height >= 24)
                {
                    double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                    double labelFontSize = Math.Clamp(9.5 * zoom, 8.0, Math.Min(15.0, height * 0.45));
                    string labelText = maxVal < 1 ? "<1 ms" : $"{maxVal} ms";
                    FormattedText ft = new FormattedText(
                        labelText,
                        CultureInfo.CurrentCulture,
                        FlowDirection.LeftToRight,
                        new Typeface("Segoe UI"),
                        labelFontSize,
                        LabelBrush ?? Brushes.Gray,
                        dpi);
                    dc.DrawText(ft, new Point(Math.Max(padX, width - padX - ft.Width - 2), 1));
                }
            }
        }
    }
}
