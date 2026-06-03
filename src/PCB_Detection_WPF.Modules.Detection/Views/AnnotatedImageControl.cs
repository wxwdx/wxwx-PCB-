using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCB_Detection_WPF.Core.Models;

namespace PCB_Detection_WPF.Modules.Detection.Views
{
    public class AnnotatedImageControl : Control
    {
        public static readonly DependencyProperty SourceProperty =
            DependencyProperty.Register("Source", typeof(BitmapSource), typeof(AnnotatedImageControl),
                new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty AnnotationsProperty =
            DependencyProperty.Register("Annotations", typeof(IEnumerable<DetectedDefect>),
                typeof(AnnotatedImageControl), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty GroundTruthAnnotationsProperty =
            DependencyProperty.Register("GroundTruthAnnotations", typeof(IEnumerable<DetectedDefect>),
                typeof(AnnotatedImageControl), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ImageWidthProperty =
            DependencyProperty.Register("ImageWidth", typeof(double), typeof(AnnotatedImageControl),
                new FrameworkPropertyMetadata(0.0));

        public static readonly DependencyProperty ImageHeightProperty =
            DependencyProperty.Register("ImageHeight", typeof(double), typeof(AnnotatedImageControl),
                new FrameworkPropertyMetadata(0.0));

        public BitmapSource Source
        {
            get => (BitmapSource)GetValue(SourceProperty);
            set => SetValue(SourceProperty, value);
        }

        public IEnumerable<DetectedDefect>? Annotations
        {
            get => (IEnumerable<DetectedDefect>?)GetValue(AnnotationsProperty);
            set => SetValue(AnnotationsProperty, value);
        }

        public IEnumerable<DetectedDefect>? GroundTruthAnnotations
        {
            get => (IEnumerable<DetectedDefect>?)GetValue(GroundTruthAnnotationsProperty);
            set => SetValue(GroundTruthAnnotationsProperty, value);
        }

        public double ImageWidth
        {
            get => (double)GetValue(ImageWidthProperty);
            set => SetValue(ImageWidthProperty, value);
        }

        public double ImageHeight
        {
            get => (double)GetValue(ImageHeightProperty);
            set => SetValue(ImageHeightProperty, value);
        }

        static AnnotatedImageControl()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(AnnotatedImageControl),
                new FrameworkPropertyMetadata(typeof(AnnotatedImageControl)));
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);

            if (Source == null)
                return;

            var imageRect = new Rect(0, 0, ActualWidth, ActualHeight);
            dc.DrawImage(Source, imageRect);

            if (ImageWidth <= 0 || ImageHeight <= 0)
                return;

            double scaleX = ActualWidth / ImageWidth;
            double scaleY = ActualHeight / ImageHeight;

            if (GroundTruthAnnotations != null)
            {
                foreach (var defect in GroundTruthAnnotations)
                    DrawDefect(dc, defect, scaleX, scaleY, dashed: true, labelPrefix: "GT ");
            }

            if (Annotations != null)
            {
                foreach (var defect in Annotations)
                {
                    if (defect.IsGroundTruth)
                        continue;
                    DrawDefect(dc, defect, scaleX, scaleY, dashed: false, labelPrefix: "");
                }
            }
        }

        private void DrawDefect(DrawingContext dc, DetectedDefect defect, double scaleX, double scaleY, bool dashed, string labelPrefix)
        {
            if (defect.BoundingBox == null || defect.BoundingBox.Count < 2)
                return;

            double x1 = defect.BoundingBox[0].X * scaleX;
            double y1 = defect.BoundingBox[0].Y * scaleY;
            double x2 = defect.BoundingBox[1].X * scaleX;
            double y2 = defect.BoundingBox[1].Y * scaleY;

            var color = ResolveColor(defect.Color, fallback: dashed ? Colors.SeaGreen : Colors.Red);
            var pen = new Pen(new SolidColorBrush(color), 2);
            if (dashed)
                pen.DashStyle = DashStyles.Dash;

            var brush = new SolidColorBrush(Color.FromArgb(40, color.R, color.G, color.B));
            var rect = new Rect(x1, y1, x2 - x1, y2 - y1);
            dc.DrawRectangle(brush, pen, rect);

            string label = $"{labelPrefix}{defect.DefectTypeName} ({defect.Confidence:P0})";
            double pixelsPerDip = 1.0;
            try
            {
                pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            }
            catch
            {
                // 尚未掛上視覺樹時使用 1.0
            }

            var text = new FormattedText(
                label,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                12,
                new SolidColorBrush(color),
                pixelsPerDip);

            dc.DrawText(text, new System.Windows.Point(x1, Math.Max(2, y1 - 18)));
        }

        private static Color ResolveColor(string? hex, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex))
                return fallback;
            try
            {
                return (Color)ColorConverter.ConvertFromString(hex)!;
            }
            catch
            {
                return fallback;
            }
        }
    }
}
