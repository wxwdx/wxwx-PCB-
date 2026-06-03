using Microsoft.Win32;
using PCB_Detection_WPF.Core.Dataset;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using System.Windows.Shapes;
using System.Windows.Input;
using System.Linq;
using System.Globalization;

namespace PCB_Detection_WPF.Shell
{
    public enum AnnotationTool { Select, Rect, Polygon, Point }
    public enum AnnotationType { Rect, Polygon, Point }

    public class Annotation
    {
        public int Id { get; set; }
        public AnnotationType Type { get; set; }
        public string DefectType { get; set; } = "";
        public List<System.Windows.Point> Points { get; set; } = new List<System.Windows.Point>();
        public bool IsSelected { get; set; } = false;
    }

    public partial class MainWindow : Window
    {
        private int defectCount = 0;
        private int annotationCount = 0;
        private int annotationIdCounter = 1;
        private Dictionary<string, string> imagePaths = new Dictionary<string, string>();
        private Dictionary<string, Core.Models.DetectionResult> detectionResultsCache = new Dictionary<string, Core.Models.DetectionResult>();
        private List<Annotation> annotations = new List<Annotation>();
        private bool isDetectionPaused = false;
        private bool isDetecting = false;
        private Stack<List<Annotation>> annotationHistory = new Stack<List<Annotation>>();
        private AnnotationTool currentTool = AnnotationTool.Select;
        private Annotation currentAnnotation = null;
        private System.Windows.Point? dragStartPoint = null;
        private bool isDrawing = false;
        private bool isInAnnotationMode = false;
        private string currentTaskName = "";
        private string currentTaskPath = "";
        private string currentImagePath = "";
        private double zoomFactor = 1.0;
        private System.Windows.Point? lastMousePos = null;
        private bool isResizing = false;
        private int resizeHandleIndex = -1;
        private bool isDragging = false;
        private int selectedPointIndex = -1;
        private string configFilePath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCB_Detection_WPF", "colors.config");
        private string yoloInferenceConfigPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCB_Detection_WPF", "yolo_inference.config");

        private Dictionary<string, Color> defectColorMap = new Dictionary<string, Color>
        {
            { "MissingHole", Colors.Red },
            { "OpenCircuit", Colors.Blue },
            { "Short", Colors.Green },
            { "SolderBall", Colors.Yellow },
            { "MouseBite", Colors.Orange },
            { "Spur", Colors.Purple },
            { "CopperExposure", Colors.Pink },
            { "SolderBridge", Colors.Cyan },
            { "ComponentMissing", Colors.Magenta },
            { "ComponentMisalignment", Colors.Lime },
            { "Tombstone", Colors.DarkRed },
            { "LiftedLead", Colors.DarkBlue },
            { "ColdSolder", Colors.DarkGreen },
            { "SolderSplash", Colors.Gold },
            { "Contamination", Colors.Brown },
            { "Crack", Colors.Gray },
            { "Delamination", Colors.Olive },
            { "Warpage", Colors.Teal }
        };

        public MainWindow()
        {
            InitializeComponent();
            LoadColorConfig();
            LoadYoloInferenceConfig();
        }

        private void UpdateProcessingTimeDisplay(TimeSpan totalElapsed, int imagesProcessed)
        {
            if (imagesProcessed <= 0)
            {
                ProcessingTimeText.Text = "处理时间: —";
                return;
            }

            double ms = totalElapsed.TotalMilliseconds;
            ProcessingTimeText.Text = imagesProcessed == 1
                ? $"处理时间: {ms:F0} ms"
                : $"处理时间: 合计 {ms:F0} ms ({imagesProcessed} 张)";
        }

        private (float confidence, float nms) ParseAndClampYoloThresholdsFromTextBoxes()
        {
            float c = 0.55f;
            float n = 0.45f;
            float.TryParse(YoloConfidenceTextBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out c);
            float.TryParse(YoloNmsTextBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out n);
            return (Math.Clamp(c, 0.01f, 0.999f), Math.Clamp(n, 0.01f, 0.999f));
        }

        private void RefreshYoloThresholdTextBoxes(float c, float n)
        {
            YoloConfidenceTextBox.Text = c.ToString("0.###", CultureInfo.InvariantCulture);
            YoloNmsTextBox.Text = n.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private void SaveYoloInferenceConfig(float confidence, float nms)
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(yoloInferenceConfigPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllLines(yoloInferenceConfigPath, new[]
                {
                    $"confidence={confidence.ToString(CultureInfo.InvariantCulture)}",
                    $"nms={nms.ToString(CultureInfo.InvariantCulture)}"
                });
            }
            catch
            {
                // 忽略写入失败
            }
        }

        private void LoadYoloInferenceConfig()
        {
            float c = 0.55f;
            float n = 0.45f;
            try
            {
                if (File.Exists(yoloInferenceConfigPath))
                {
                    foreach (string line in File.ReadAllLines(yoloInferenceConfigPath))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                        string val = line.Substring(eq + 1).Trim();
                        if (key == "confidence" && float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float fc))
                            c = fc;
                        if (key == "nms" && float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float fn))
                            n = fn;
                    }
                }
            }
            catch
            {
                // 使用默认
            }

            float cc = Math.Clamp(c, 0.01f, 0.999f);
            float nn = Math.Clamp(n, 0.01f, 0.999f);
            RefreshYoloThresholdTextBoxes(cc, nn);
        }

        private void YoloThreshold_LostFocus(object sender, RoutedEventArgs e)
        {
            var (c, n) = ParseAndClampYoloThresholdsFromTextBoxes();
            RefreshYoloThresholdTextBoxes(c, n);
            SaveYoloInferenceConfig(c, n);
        }

        private void UpdateStatus(string message)
        {
            StatusText.Text = message;
        }

        private void UpdateStatistics()
        {
            int imageCount = ImageListBox.Items.Count;
            StatisticsText.Text = $"图像数: {imageCount} | 标注数: {annotationCount} | 缺陷数: {defectCount}";
        }

        private void ShowImage(string imagePath)
        {
            if (File.Exists(imagePath))
            {
                try
                {
                    currentImagePath = imagePath;
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new System.Uri(imagePath);
                    bitmap.EndInit();
                    DisplayImage.Source = bitmap;
                    DisplayImage.Width = bitmap.PixelWidth;
                    DisplayImage.Height = bitmap.PixelHeight;
                    DisplayImage.RenderTransform = new ScaleTransform(zoomFactor, zoomFactor);
                    NoImageText.Visibility = Visibility.Collapsed;
                    DisplayImage.Visibility = Visibility.Visible;
                    LoadAnnotationsForImage(imagePath);
                    
                    DrawCachedDetectionResults(imagePath);
                }
                catch
                {
                    DisplayImage.Source = null;
                    NoImageText.Visibility = Visibility.Visible;
                    DisplayImage.Visibility = Visibility.Collapsed;
                    MessageBox.Show("无法加载图像文件", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            else
            {
                DisplayImage.Source = null;
                NoImageText.Visibility = Visibility.Visible;
                DisplayImage.Visibility = Visibility.Collapsed;
            }
        }

        private void SaveAnnotationHistory()
        {
            annotationHistory.Push(new List<Annotation>(annotations));
            if (annotationHistory.Count > 50) annotationHistory.Pop();
        }

        private Color GetDefectColor(string defectType)
        {
            if (defectColorMap.TryGetValue(defectType, out Color color))
            {
                return color;
            }
            return Colors.Blue;
        }

        private void DrawAnnotations()
        {
            List<UIElement> shapesToRemove = new List<UIElement>();
            foreach (UIElement child in ImageCanvas.Children)
            {
                if (child is Shape || child is Canvas || child is TextBlock)
                {
                    shapesToRemove.Add(child);
                }
            }
            foreach (var shape in shapesToRemove)
            {
                ImageCanvas.Children.Remove(shape);
            }

            foreach (var annotation in annotations)
            {
                Color baseColor = GetDefectColor(annotation.DefectType);
                Color color = annotation.IsSelected ? Colors.Red : baseColor;
                SolidColorBrush fillBrush = new SolidColorBrush(color);
                fillBrush.Opacity = annotation.IsSelected ? 0.6 : 0.3;
                SolidColorBrush strokeBrush = new SolidColorBrush(color);

                switch (annotation.Type)
                {
                    case AnnotationType.Rect:
                        if (annotation.Points.Count >= 2)
                        {
                            double x = Math.Min(annotation.Points[0].X, annotation.Points[1].X);
                            double y = Math.Min(annotation.Points[0].Y, annotation.Points[1].Y);
                            double width = Math.Abs(annotation.Points[1].X - annotation.Points[0].X);
                            double height = Math.Abs(annotation.Points[1].Y - annotation.Points[0].Y);
                            
                            Rectangle rect = new Rectangle
                            {
                                Width = width * zoomFactor,
                                Height = height * zoomFactor,
                                Fill = fillBrush,
                                Stroke = strokeBrush,
                                StrokeThickness = annotation.IsSelected ? 3 : 2,
                                Margin = new Thickness(x * zoomFactor, y * zoomFactor, 0, 0)
                            };
                            ImageCanvas.Children.Add(rect);

                            TextBlock defectLabel = new TextBlock
                            {
                                Text = annotation.DefectType,
                                Foreground = strokeBrush,
                                Background = Brushes.Transparent,
                                FontSize = 10,
                                FontWeight = FontWeights.Bold,
                                Padding = new Thickness(2),
                                Margin = new Thickness(x * zoomFactor + width * zoomFactor + 5, y * zoomFactor - 15, 0, 0)
                            };
                            ImageCanvas.Children.Add(defectLabel);

                            if (annotation.IsSelected)
                            {
                                DrawResizeHandles(x, y, width, height);
                            }
                        }
                        break;

                    case AnnotationType.Polygon:
                        if (annotation.Points.Count >= 2)
                        {
                            if (annotation.Points.Count >= 3)
                            {
                                Polygon poly = new Polygon
                                {
                                    Fill = fillBrush,
                                    Stroke = strokeBrush,
                                    StrokeThickness = annotation.IsSelected ? 3 : 2
                                };
                                foreach (var point in annotation.Points)
                                {
                                    poly.Points.Add(new System.Windows.Point(point.X * zoomFactor, point.Y * zoomFactor));
                                }
                                poly.Points.Add(new System.Windows.Point(annotation.Points[0].X * zoomFactor, annotation.Points[0].Y * zoomFactor));
                                ImageCanvas.Children.Add(poly);
                            }
                            else
                            {
                                Polyline line = new Polyline
                                {
                                    Stroke = strokeBrush,
                                    StrokeThickness = 2,
                                    StrokeDashArray = new DoubleCollection { 4, 4 }
                                };
                                foreach (var point in annotation.Points)
                                {
                                    line.Points.Add(new System.Windows.Point(point.X * zoomFactor, point.Y * zoomFactor));
                                }
                                ImageCanvas.Children.Add(line);
                            }

                            int pointNum = 1;
                            foreach (var point in annotation.Points)
                            {
                                Ellipse pointMarker = new Ellipse
                                {
                                    Width = 8 * zoomFactor,
                                    Height = 8 * zoomFactor,
                                    Fill = Brushes.White,
                                    Stroke = strokeBrush,
                                    StrokeThickness = 2,
                                    Margin = new Thickness(point.X * zoomFactor - 4, point.Y * zoomFactor - 4, 0, 0)
                                };
                                ImageCanvas.Children.Add(pointMarker);

                                TextBlock tb = new TextBlock
                                {
                                    Text = pointNum.ToString(),
                                    Foreground = Brushes.Black,
                                    FontSize = 8,
                                    FontWeight = FontWeights.Bold,
                                    Width = 14,
                                    Height = 14,
                                    TextAlignment = TextAlignment.Center,
                                    Margin = new Thickness(point.X * zoomFactor - 7, point.Y * zoomFactor - 16, 0, 0),
                                    Opacity = 0.9
                                };
                                ImageCanvas.Children.Add(tb);
                                pointNum++;
                            }

                            if (annotation.Points.Count > 0)
                            {
                                TextBlock defectLabel = new TextBlock
                                {
                                    Text = annotation.DefectType,
                                    Foreground = strokeBrush,
                                    Background = Brushes.Transparent,
                                    FontSize = 10,
                                    FontWeight = FontWeights.Bold,
                                    Padding = new Thickness(2),
                                    Margin = new Thickness(annotation.Points[0].X * zoomFactor + 15, annotation.Points[0].Y * zoomFactor - 15, 0, 0)
                                };
                                ImageCanvas.Children.Add(defectLabel);
                            }
                        }
                        break;

                    case AnnotationType.Point:
                        if (annotation.Points.Count >= 2)
                        {
                            Polyline line = new Polyline
                            {
                                Stroke = strokeBrush,
                                StrokeThickness = annotation.IsSelected ? 3 : 2,
                                SnapsToDevicePixels = true
                            };
                            foreach (var point in annotation.Points)
                            {
                                line.Points.Add(new System.Windows.Point(point.X * zoomFactor, point.Y * zoomFactor));
                            }
                            line.Points.Add(new System.Windows.Point(annotation.Points[0].X * zoomFactor, annotation.Points[0].Y * zoomFactor));
                            ImageCanvas.Children.Add(line);
                        }

                        int pointIndex = 1;
                        foreach (var point in annotation.Points)
                        {
                            int currentIndex = pointIndex - 1;
                            bool isPointSelected = annotation.IsSelected && currentIndex == selectedPointIndex;
                            
                            Ellipse ellipse = new Ellipse
                            {
                                Width = (isPointSelected ? 14 : (annotation.IsSelected ? 10 : 8)) * zoomFactor,
                                Height = (isPointSelected ? 14 : (annotation.IsSelected ? 10 : 8)) * zoomFactor,
                                Fill = isPointSelected ? Brushes.White : (annotation.IsSelected ? strokeBrush : Brushes.White),
                                Stroke = strokeBrush,
                                StrokeThickness = isPointSelected ? 4 : (annotation.IsSelected ? 3 : 2),
                                Margin = new Thickness(point.X * zoomFactor - (isPointSelected ? 7 : (annotation.IsSelected ? 5 : 4)), point.Y * zoomFactor - (isPointSelected ? 7 : (annotation.IsSelected ? 5 : 4)), 0, 0),
                                SnapsToDevicePixels = true
                            };
                            ImageCanvas.Children.Add(ellipse);

                            TextBlock tb = new TextBlock
                            {
                                Text = pointIndex.ToString(),
                                Foreground = isPointSelected ? Brushes.Black : (annotation.IsSelected ? Brushes.White : Brushes.Black),
                                FontSize = 8,
                                FontWeight = FontWeights.Bold,
                                Width = 14,
                                Height = 14,
                                TextAlignment = TextAlignment.Center,
                                Margin = new Thickness(point.X * zoomFactor - 7, point.Y * zoomFactor - 7, 0, 0),
                                Opacity = 0.9,
                                SnapsToDevicePixels = true
                            };
                            ImageCanvas.Children.Add(tb);
                            pointIndex++;
                        }

                        if (annotation.Points.Count > 0)
                        {
                            TextBlock defectLabel = new TextBlock
                            {
                                Text = annotation.DefectType,
                                Foreground = strokeBrush,
                                Background = Brushes.Transparent,
                                FontSize = 10,
                                FontWeight = FontWeights.Bold,
                                Padding = new Thickness(2),
                                Margin = new Thickness(annotation.Points[0].X * zoomFactor + 15, annotation.Points[0].Y * zoomFactor - 15, 0, 0),
                                SnapsToDevicePixels = true
                            };
                            ImageCanvas.Children.Add(defectLabel);
                        }
                        break;
                }
            }

            DrawCurrentAnnotation();
        }

        private void DrawCurrentAnnotation()
        {
            if (currentAnnotation == null || currentAnnotation.Points.Count == 0)
                return;

            Color baseColor = GetDefectColor(currentAnnotation.DefectType);
            SolidColorBrush fillBrush = new SolidColorBrush(baseColor);
            fillBrush.Opacity = 0.3;
            SolidColorBrush strokeBrush = new SolidColorBrush(baseColor);

            switch (currentAnnotation.Type)
            {
                case AnnotationType.Rect:
                    if (currentAnnotation.Points.Count >= 2)
                    {
                        double x = Math.Min(currentAnnotation.Points[0].X, currentAnnotation.Points[1].X);
                        double y = Math.Min(currentAnnotation.Points[0].Y, currentAnnotation.Points[1].Y);
                        double width = Math.Abs(currentAnnotation.Points[1].X - currentAnnotation.Points[0].X);
                        double height = Math.Abs(currentAnnotation.Points[1].Y - currentAnnotation.Points[0].Y);

                        Rectangle rect = new Rectangle
                        {
                            Width = width * zoomFactor,
                            Height = height * zoomFactor,
                            Fill = fillBrush,
                            Stroke = strokeBrush,
                            StrokeThickness = 2,
                            Margin = new Thickness(x * zoomFactor, y * zoomFactor, 0, 0)
                        };
                        ImageCanvas.Children.Add(rect);

                        TextBlock sizeLabel = new TextBlock
                        {
                            Text = $"W:{width:F1} H:{height:F1}",
                            Foreground = Brushes.White,
                            Background = Brushes.Black,
                            FontSize = 8,
                            FontWeight = FontWeights.Bold,
                            Padding = new Thickness(3),
                            Margin = new Thickness(x * zoomFactor, y * zoomFactor - 25, 0, 0),
                            Opacity = 0.85
                        };
                        ImageCanvas.Children.Add(sizeLabel);
                    }
                    break;

                case AnnotationType.Polygon:
                    if (currentAnnotation.Points.Count >= 2)
                    {
                        Polyline line = new Polyline
                        {
                            Stroke = strokeBrush,
                            StrokeThickness = 2,
                            StrokeDashArray = new DoubleCollection { 4, 4 }
                        };
                        foreach (var point in currentAnnotation.Points)
                        {
                            line.Points.Add(new System.Windows.Point(point.X * zoomFactor, point.Y * zoomFactor));
                        }
                        ImageCanvas.Children.Add(line);
                    }

                    int pointNum = 1;
                    foreach (var point in currentAnnotation.Points)
                    {
                        Ellipse pointMarker = new Ellipse
                        {
                            Width = 8 * zoomFactor,
                            Height = 8 * zoomFactor,
                            Fill = Brushes.White,
                            Stroke = strokeBrush,
                            StrokeThickness = 2,
                            Margin = new Thickness(point.X * zoomFactor - 4, point.Y * zoomFactor - 4, 0, 0)
                        };
                        ImageCanvas.Children.Add(pointMarker);

                        TextBlock tb = new TextBlock
                        {
                            Text = pointNum.ToString(),
                            Foreground = Brushes.Black,
                            FontSize = 8,
                            FontWeight = FontWeights.Bold,
                            Width = 14,
                            Height = 14,
                            TextAlignment = TextAlignment.Center,
                            Margin = new Thickness(point.X * zoomFactor - 7, point.Y * zoomFactor - 16, 0, 0),
                            Opacity = 0.9
                        };
                        ImageCanvas.Children.Add(tb);
                        pointNum++;
                    }
                    break;

                case AnnotationType.Point:
                    if (currentAnnotation.Points.Count >= 2)
                    {
                        Polyline line = new Polyline
                        {
                            Stroke = strokeBrush,
                            StrokeThickness = 2,
                            SnapsToDevicePixels = true
                        };
                        foreach (var point in currentAnnotation.Points)
                        {
                            line.Points.Add(new System.Windows.Point(point.X * zoomFactor, point.Y * zoomFactor));
                        }
                        line.Points.Add(new System.Windows.Point(currentAnnotation.Points[0].X * zoomFactor, currentAnnotation.Points[0].Y * zoomFactor));
                        ImageCanvas.Children.Add(line);
                    }

                    int ptIndex = 1;
                    foreach (var point in currentAnnotation.Points)
                    {
                        Ellipse ellipse = new Ellipse
                        {
                            Width = 8 * zoomFactor,
                            Height = 8 * zoomFactor,
                            Fill = Brushes.White,
                            Stroke = strokeBrush,
                            StrokeThickness = 2,
                            Margin = new Thickness(point.X * zoomFactor - 4, point.Y * zoomFactor - 4, 0, 0),
                            SnapsToDevicePixels = true
                        };
                        ImageCanvas.Children.Add(ellipse);

                        TextBlock tb = new TextBlock
                        {
                            Text = ptIndex.ToString(),
                            Foreground = Brushes.Black,
                            FontSize = 8,
                            FontWeight = FontWeights.Bold,
                            Width = 14,
                            Height = 14,
                            TextAlignment = TextAlignment.Center,
                            Margin = new Thickness(point.X * zoomFactor - 7, point.Y * zoomFactor - 7, 0, 0),
                            Opacity = 0.9,
                            SnapsToDevicePixels = true
                        };
                        ImageCanvas.Children.Add(tb);
                        ptIndex++;
                    }

                    if (currentAnnotation.Points.Count > 0)
                    {
                        TextBlock defectLabel = new TextBlock
                        {
                            Text = currentAnnotation.DefectType,
                            Foreground = strokeBrush,
                            Background = Brushes.Transparent,
                            FontSize = 10,
                            FontWeight = FontWeights.Bold,
                            Padding = new Thickness(2),
                            Margin = new Thickness(currentAnnotation.Points[0].X * zoomFactor + 15, currentAnnotation.Points[0].Y * zoomFactor - 15, 0, 0)
                        };
                        ImageCanvas.Children.Add(defectLabel);
                    }
                    break;
            }
        }

        private void DrawResizeHandles(double x, double y, double width, double height)
        {
            double handleSize = 8;
            SolidColorBrush handleBrush = Brushes.White;
            SolidColorBrush borderBrush = Brushes.Black;

            DrawHandle(x * zoomFactor - handleSize / 2, y * zoomFactor - handleSize / 2, handleSize, handleBrush, borderBrush);
            DrawHandle(x * zoomFactor + width * zoomFactor - handleSize / 2, y * zoomFactor - handleSize / 2, handleSize, handleBrush, borderBrush);
            DrawHandle(x * zoomFactor - handleSize / 2, y * zoomFactor + height * zoomFactor - handleSize / 2, handleSize, handleBrush, borderBrush);
            DrawHandle(x * zoomFactor + width * zoomFactor - handleSize / 2, y * zoomFactor + height * zoomFactor - handleSize / 2, handleSize, handleBrush, borderBrush);
        }

        private void DrawHandle(double x, double y, double size, Brush fill, Brush stroke)
        {
            Rectangle handle = new Rectangle
            {
                Width = size,
                Height = size,
                Fill = fill,
                Stroke = stroke,
                StrokeThickness = 1,
                Margin = new Thickness(x, y, 0, 0)
            };
            ImageCanvas.Children.Add(handle);
        }

        private void DrawPointNumbers(Annotation annotation)
        {
            int index = 1;
            foreach (var point in annotation.Points)
            {
                TextBlock tb = new TextBlock
                {
                    Text = index.ToString(),
                    Foreground = Brushes.White,
                    Background = new SolidColorBrush(GetDefectColor(annotation.DefectType)),
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Width = 16,
                    Height = 16,
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(point.X * zoomFactor - 8, point.Y * zoomFactor - 20, 0, 0)
                };
                ImageCanvas.Children.Add(tb);
                index++;
            }
        }

        private void UpdateAnnotationList()
        {
            AnnotationList.Items.Clear();
            foreach (var annotation in annotations)
            {
                AnnotationList.Items.Add($"{annotation.Id}: {annotation.DefectType} ({annotation.Type})");
            }
        }

        private void LoadAnnotationsForImage(string imagePath)
        {
            annotations.Clear();
            annotationCount = 0;

            string fileName = System.IO.Path.GetFileNameWithoutExtension(imagePath);
            string xmlFileName = fileName + ".xml";
            
            List<string> possiblePaths = new List<string>();
            
            possiblePaths.Add(System.IO.Path.ChangeExtension(imagePath, ".xml"));
            
            possiblePaths.Add(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(imagePath), "Annotations", xmlFileName));
            
            if (!string.IsNullOrEmpty(currentTaskPath))
            {
                possiblePaths.Add(System.IO.Path.Combine(currentTaskPath, "Annotations", xmlFileName));
            }
            
            string imagesDir = System.IO.Path.GetDirectoryName(imagePath);
            string parentDir = System.IO.Path.GetDirectoryName(imagesDir);
            if (!string.IsNullOrEmpty(parentDir))
            {
                possiblePaths.Add(System.IO.Path.Combine(parentDir, "Annotations", xmlFileName));
            }

            var vocRoot = PcbVocYoloDataset.ResolveVocRoot(imagesDir ?? "");
            possiblePaths.Add(System.IO.Path.Combine(vocRoot, "Annotations", xmlFileName));
            
            foreach (string xmlPath in possiblePaths)
            {
                if (File.Exists(xmlPath))
                {
                    try
                    {
                        LoadAnnotationsFromXml(xmlPath);
                        break;
                    }
                    catch { }
                }
            }

            UpdateAnnotationList();
            UpdateStatistics();
            DrawAnnotations();
        }

        private void LoadAnnotationsFromXml(string xmlPath)
        {
            string content = File.ReadAllText(xmlPath);
            
            System.Xml.XmlDocument doc = new System.Xml.XmlDocument();
            doc.LoadXml(content);
            
            System.Xml.XmlNodeList objectNodes = doc.SelectNodes("//object");
            foreach (System.Xml.XmlNode objNode in objectNodes)
            {
                string defectType = objNode.SelectSingleNode("name")?.InnerText ?? "Unknown";
                string typeStr = objNode.SelectSingleNode("type")?.InnerText ?? "Rect";
                
                Annotation annotation = new Annotation
                {
                    Id = annotationIdCounter++,
                    DefectType = defectType
                };

                switch (typeStr)
                {
                    case "Polygon":
                        annotation.Type = AnnotationType.Polygon;
                        System.Xml.XmlNodeList pointNodes = objNode.SelectNodes("polygon/pt");
                        foreach (System.Xml.XmlNode ptNode in pointNodes)
                        {
                            double x = double.Parse(ptNode.SelectSingleNode("x")?.InnerText ?? "0");
                            double y = double.Parse(ptNode.SelectSingleNode("y")?.InnerText ?? "0");
                            annotation.Points.Add(new System.Windows.Point(x, y));
                        }
                        break;
                    case "Point":
                        annotation.Type = AnnotationType.Point;
                        System.Xml.XmlNodeList pointNodes2 = objNode.SelectNodes("points/pt");
                        foreach (System.Xml.XmlNode ptNode in pointNodes2)
                        {
                            double x = double.Parse(ptNode.SelectSingleNode("x")?.InnerText ?? "0");
                            double y = double.Parse(ptNode.SelectSingleNode("y")?.InnerText ?? "0");
                            annotation.Points.Add(new System.Windows.Point(x, y));
                        }
                        break;
                    default:
                        annotation.Type = AnnotationType.Rect;
                        double xmin = double.Parse(objNode.SelectSingleNode("bndbox/xmin")?.InnerText ?? "0");
                        double ymin = double.Parse(objNode.SelectSingleNode("bndbox/ymin")?.InnerText ?? "0");
                        double xmax = double.Parse(objNode.SelectSingleNode("bndbox/xmax")?.InnerText ?? "0");
                        double ymax = double.Parse(objNode.SelectSingleNode("bndbox/ymax")?.InnerText ?? "0");
                        annotation.Points.Add(new System.Windows.Point(xmin, ymin));
                        annotation.Points.Add(new System.Windows.Point(xmax, ymax));
                        break;
                }
                
                annotations.Add(annotation);
                annotationCount++;
            }
        }

        private void SaveAnnotations(string imagePath)
        {
            string imageDir = System.IO.Path.GetDirectoryName(imagePath);
            string annotationsDir = System.IO.Path.Combine(imageDir, "Annotations");
            Directory.CreateDirectory(annotationsDir);

            string xmlPath = System.IO.Path.Combine(annotationsDir, System.IO.Path.ChangeExtension(System.IO.Path.GetFileName(imagePath), ".xml"));

            string xmlContent = $@"<annotation>
  <folder>{currentTaskName}</folder>
  <filename>{System.IO.Path.GetFileName(imagePath)}</filename>
  <path>{imagePath}</path>
";

            foreach (var annotation in annotations)
            {
                string typeStr = annotation.Type.ToString();
                xmlContent += $"  <object>\n    <name>{annotation.DefectType}</name>\n    <type>{typeStr}</type>\n";

                switch (annotation.Type)
                {
                    case AnnotationType.Rect:
                        if (annotation.Points.Count >= 2)
                        {
                            double xmin = Math.Min(annotation.Points[0].X, annotation.Points[1].X);
                            double ymin = Math.Min(annotation.Points[0].Y, annotation.Points[1].Y);
                            double xmax = Math.Max(annotation.Points[0].X, annotation.Points[1].X);
                            double ymax = Math.Max(annotation.Points[0].Y, annotation.Points[1].Y);
                            xmlContent += $"    <bndbox>\n      <xmin>{xmin}</xmin>\n      <ymin>{ymin}</ymin>\n      <xmax>{xmax}</xmax>\n      <ymax>{ymax}</ymax>\n    </bndbox>\n";
                        }
                        break;
                    case AnnotationType.Polygon:
                        xmlContent += "    <polygon>\n";
                        foreach (var point in annotation.Points)
                        {
                            xmlContent += $"      <pt>\n        <x>{point.X}</x>\n        <y>{point.Y}</y>\n      </pt>\n";
                        }
                        xmlContent += "    </polygon>\n";
                        break;
                    case AnnotationType.Point:
                        xmlContent += "    <points>\n";
                        foreach (var point in annotation.Points)
                        {
                            xmlContent += $"      <pt>\n        <x>{point.X}</x>\n        <y>{point.Y}</y>\n      </pt>\n";
                        }
                        xmlContent += "    </points>\n";
                        break;
                }
                xmlContent += "  </object>\n";
            }

            xmlContent += "</annotation>";
            File.WriteAllText(xmlPath, xmlContent);
        }

        private void NewTask_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new InputDialog("新建任务", "请输入任务名称:");
            if (dialog.ShowDialog() == true)
            {
                currentTaskName = dialog.InputText;
                
                var folderDialog = new OpenFolderDialog();
                if (folderDialog.ShowDialog() == true)
                {
                    currentTaskPath = System.IO.Path.Combine(folderDialog.FolderName, currentTaskName);
                    Directory.CreateDirectory(currentTaskPath);
                    Directory.CreateDirectory(System.IO.Path.Combine(currentTaskPath, "Annotations"));
                    Directory.CreateDirectory(System.IO.Path.Combine(currentTaskPath, "Images"));
                    
                    TaskNameText.Text = $"任务: {currentTaskName}";
                    UpdateStatus($"任务 '{currentTaskName}' 创建成功");
                    MessageBox.Show($"任务 '{currentTaskName}' 创建成功！\n路径: {currentTaskPath}", "任务创建", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
        }

        private void OpenTask_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog();
            if (dialog.ShowDialog() == true)
            {
                currentTaskPath = dialog.FolderName;
                currentTaskName = System.IO.Path.GetFileName(currentTaskPath);
                
                TaskNameText.Text = $"任务: {currentTaskName}";
                
                string[] possibleImageDirs = { "Images", "JPEGImages", "img", "images", "dataset" };
                string imagesDir = null;
                
                foreach (string dirName in possibleImageDirs)
                {
                    string path = System.IO.Path.Combine(currentTaskPath, dirName);
                    if (Directory.Exists(path))
                    {
                        imagesDir = path;
                        break;
                    }
                }
                
                if (imagesDir != null)
                {
                    string[] imageExtensions = { ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff" };
                    string[] files = Directory.GetFiles(imagesDir);
                    
                    ImageListBox.Items.Clear();
                    imagePaths.Clear();
                    
                    foreach (string file in files)
                    {
                        string ext = System.IO.Path.GetExtension(file).ToLower();
                        if (imageExtensions.Contains(ext))
                        {
                            string fileName = System.IO.Path.GetFileName(file);
                            imagePaths.Add(fileName, file);
                            ImageListBox.Items.Add(new ListBoxItem { Content = fileName });
                        }
                    }
                    
                    UpdateStatistics();
                    UpdateStatus($"任务 '{currentTaskName}' 打开成功");
                }
                else
                {
                    MessageBox.Show("任务文件夹格式不正确\n\n请确保文件夹包含以下任一子文件夹:\n- Images\n- JPEGImages\n- img\n- images\n- dataset", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void Annotation_Click(object sender, RoutedEventArgs e)
        {
            isInAnnotationMode = !isInAnnotationMode;
            AnnotationModeItem.IsChecked = isInAnnotationMode;
            
            if (isInAnnotationMode)
            {
                UpdateStatus("标注模式已开启");
                SelectToolBtn.IsChecked = true;
                currentTool = AnnotationTool.Select;
            }
            else
            {
                UpdateStatus("标注模式已关闭");
            }
        }

        private void ImportVoc_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog();
            if (dialog.ShowDialog() == true)
            {
                string vocPath = dialog.FolderName;
                string imagesDir = System.IO.Path.Combine(vocPath, "JPEGImages");
                string annotationsDir = System.IO.Path.Combine(vocPath, "Annotations");
                
                if (Directory.Exists(imagesDir) && Directory.Exists(annotationsDir))
                {
                    ImageListBox.Items.Clear();
                    imagePaths.Clear();
                    
                    foreach (string file in Directory.GetFiles(imagesDir))
                    {
                        string ext = System.IO.Path.GetExtension(file).ToLower();
                        if (ext == ".jpg" || ext == ".jpeg")
                        {
                            string fileName = System.IO.Path.GetFileName(file);
                            imagePaths.Add(fileName, file);
                            ImageListBox.Items.Add(new ListBoxItem { Content = fileName });
                        }
                    }
                    
                    UpdateStatistics();
                    UpdateStatus($"已导入 {ImageListBox.Items.Count} 张图像");
                    MessageBox.Show($"VOC标注导入完成，共 {ImageListBox.Items.Count} 张图像", "导入完成", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    MessageBox.Show("不是有效的VOC数据集格式", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ExportVoc_Click(object sender, RoutedEventArgs e)
        {
            if (ImageListBox.Items.Count == 0)
            {
                MessageBox.Show("没有图像可导出", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new OpenFolderDialog();
            if (dialog.ShowDialog() == true)
            {
                string exportPath = dialog.FolderName;
                string imagesDir = System.IO.Path.Combine(exportPath, "JPEGImages");
                string annotationsDir = System.IO.Path.Combine(exportPath, "Annotations");
                
                Directory.CreateDirectory(imagesDir);
                Directory.CreateDirectory(annotationsDir);
                
                foreach (var item in ImageListBox.Items)
                {
                    ListBoxItem listItem = item as ListBoxItem;
                    if (listItem == null || listItem.Content == null) continue;
                    
                    string fileName = listItem.Content.ToString();
                    if (string.IsNullOrEmpty(fileName)) continue;
                    
                    if (imagePaths.TryGetValue(fileName, out string sourcePath))
                    {
                        string destPath = System.IO.Path.Combine(imagesDir, fileName);
                        File.Copy(sourcePath, destPath, true);
                        
                        SaveAnnotations(sourcePath);
                    }
                }
                
                UpdateStatus("VOC标注导出完成");
                MessageBox.Show($"VOC标注导出完成，路径: {exportPath}", "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void Training_Click(object sender, RoutedEventArgs e)
        {
            var folderDialog = new OpenFolderDialog();
            if (folderDialog.ShowDialog() == true)
            {
                string datasetPath = folderDialog.FolderName;
                
                string defaultOutputPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models");
                System.IO.Directory.CreateDirectory(defaultOutputPath);
                
                var outputDialog = new OpenFolderDialog();
                outputDialog.InitialDirectory = defaultOutputPath;
                if (outputDialog.ShowDialog() == true)
                {
                    string outputPath = outputDialog.FolderName;

                    TrainingDialog dialog = new TrainingDialog(datasetPath, outputPath);
                    dialog.ShowDialog();
                    
                    UpdateStatus("训练完成");
                }
            }
        }

        private void ModelManagement_Click(object sender, RoutedEventArgs e)
        {
            UpdateStatus("模型管理");
            MessageBox.Show("模型管理功能已启用", "模型管理", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void Detection_Click(object sender, RoutedEventArgs e)
        {
            UpdateStatus("实时检测模式");
            MessageBox.Show("实时检测功能已启用", "检测", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void DetectWithOpenCV_Click(object sender, RoutedEventArgs e)
        {
            if (ImageListBox.Items.Count == 0)
            {
                MessageBox.Show("请先打开图像", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            UpdateStatus("使用OpenCV检测...");
            DetectionResultsList.Items.Clear();
            defectCount = 0;
            isDetecting = true;
            isDetectionPaused = false;
            PauseDetectionButton.IsEnabled = true;
            PauseDetectionButton.Content = "暂停";

            TimeSpan totalProcessingOpenCv = TimeSpan.Zero;
            int processedCountOpenCv = 0;

            try
            {
                var detectionService = new Services.DetectionService();

                List<int> indicesToProcess = new List<int>();

                if (ImageListBox.SelectedItems.Count > 0)
                {
                    foreach (var selectedItem in ImageListBox.SelectedItems)
                    {
                        int index = ImageListBox.Items.IndexOf(selectedItem);
                        if (index >= 0)
                        {
                            indicesToProcess.Add(index);
                        }
                    }
                    UpdateStatus($"检测选中的 {indicesToProcess.Count} 张图片...");
                }
                else
                {
                    for (int i = 0; i < ImageListBox.Items.Count; i++)
                    {
                        indicesToProcess.Add(i);
                    }
                    UpdateStatus($"检测全部 {indicesToProcess.Count} 张图片...");
                }

                foreach (int idx in indicesToProcess)
                {
                    while (isDetectionPaused)
                    {
                        await Task.Delay(100);
                    }

                    if (!isDetecting) break;

                    string imageName = ImageListBox.Items[idx].ToString();
                    if (!imagePaths.TryGetValue(imageName, out string imagePath)) continue;

                    string fileName = System.IO.Path.GetFileName(imagePath);
                    UpdateStatus($"正在检测: {fileName} ({indicesToProcess.IndexOf(idx) + 1}/{indicesToProcess.Count})");

                    var result = await detectionService.Detect(imagePath, Core.Enums.DetectionMethod.OpenCV);
                    detectionResultsCache[imagePath] = result;
                    totalProcessingOpenCv += result.ProcessingTime;
                    processedCountOpenCv++;

                    if (result.Defects != null && result.Defects.Any())
                    {
                        foreach (var defect in result.Defects)
                        {
                            DetectionResultsList.Items.Add($"{defect.DefectTypeName} ({(defect.Confidence * 100):F0}%)");
                            defectCount++;
                        }
                    }

                    if (currentImagePath == imagePath)
                    {
                        DrawDetectionResults(result);
                    }

                    await Task.Delay(10);
                }

                SaveDetectionResultsToXml();
                UpdateStatistics();
                UpdateProcessingTimeDisplay(totalProcessingOpenCv, processedCountOpenCv);
                MessageBox.Show($"OpenCV检测完成，共检测到{defectCount}个缺陷", "检测完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                UpdateProcessingTimeDisplay(totalProcessingOpenCv, processedCountOpenCv);
                MessageBox.Show($"检测过程中发生错误: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                isDetecting = false;
                PauseDetectionButton.IsEnabled = false;
            }
        }

        private async void DetectWithHalcon_Click(object sender, RoutedEventArgs e)
        {
            if (ImageListBox.Items.Count == 0)
            {
                MessageBox.Show("请先打开图像", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            UpdateStatus("使用Halcon检测...");
            DetectionResultsList.Items.Clear();
            defectCount = 0;
            isDetecting = true;
            isDetectionPaused = false;
            PauseDetectionButton.IsEnabled = true;
            PauseDetectionButton.Content = "暂停";

            TimeSpan totalProcessingHalcon = TimeSpan.Zero;
            int processedCountHalcon = 0;

            try
            {
                var detectionService = new Services.DetectionService();

                List<int> indicesToProcess = new List<int>();

                if (ImageListBox.SelectedItems.Count > 0)
                {
                    foreach (var selectedItem in ImageListBox.SelectedItems)
                    {
                        int index = ImageListBox.Items.IndexOf(selectedItem);
                        if (index >= 0)
                        {
                            indicesToProcess.Add(index);
                        }
                    }
                    UpdateStatus($"检测选中的 {indicesToProcess.Count} 张图片...");
                }
                else
                {
                    for (int i = 0; i < ImageListBox.Items.Count; i++)
                    {
                        indicesToProcess.Add(i);
                    }
                    UpdateStatus($"检测全部 {indicesToProcess.Count} 张图片...");
                }

                foreach (int idx in indicesToProcess)
                {
                    while (isDetectionPaused)
                    {
                        await Task.Delay(100);
                    }

                    if (!isDetecting) break;

                    string imageName = ImageListBox.Items[idx].ToString();
                    if (!imagePaths.TryGetValue(imageName, out string imagePath)) continue;

                    string fileName = System.IO.Path.GetFileName(imagePath);
                    UpdateStatus($"正在检测: {fileName} ({indicesToProcess.IndexOf(idx) + 1}/{indicesToProcess.Count})");

                    var result = await detectionService.Detect(imagePath, Core.Enums.DetectionMethod.Halcon);
                    detectionResultsCache[imagePath] = result;
                    totalProcessingHalcon += result.ProcessingTime;
                    processedCountHalcon++;

                    if (result.Defects != null && result.Defects.Any())
                    {
                        foreach (var defect in result.Defects)
                        {
                            DetectionResultsList.Items.Add($"{defect.DefectTypeName} ({(defect.Confidence * 100):F0}%)");
                            defectCount++;
                        }
                    }

                    if (currentImagePath == imagePath)
                    {
                        DrawDetectionResults(result);
                    }

                    await Task.Delay(10);
                }

                SaveDetectionResultsToXml();
                UpdateStatistics();
                UpdateProcessingTimeDisplay(totalProcessingHalcon, processedCountHalcon);
                MessageBox.Show($"Halcon检测完成，共检测到{defectCount}个缺陷", "检测完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                UpdateProcessingTimeDisplay(totalProcessingHalcon, processedCountHalcon);
                MessageBox.Show($"检测过程中发生错误: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                isDetecting = false;
                PauseDetectionButton.IsEnabled = false;
            }
        }

        private async void DetectWithYOLO_Click(object sender, RoutedEventArgs e)
        {
            if (ImageListBox.Items.Count == 0)
            {
                MessageBox.Show("请先打开图像", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (isDetecting)
            {
                isDetectionPaused = !isDetectionPaused;
                PauseDetectionButton.Content = isDetectionPaused ? "继续" : "暂停";
                UpdateStatus(isDetectionPaused ? "检测已暂停" : "恢复检测...");
                return;
            }

            UpdateStatus("使用YOLO检测...");
            DetectionResultsList.Items.Clear();
            isDetecting = true;
            isDetectionPaused = false;
            PauseDetectionButton.IsEnabled = true;
            PauseDetectionButton.Content = "暂停";

            TimeSpan totalProcessingYolo = TimeSpan.Zero;
            int processedCountYolo = 0;

            try
            {
                var detectionService = new Services.DetectionService();
                var (conf, nms) = ParseAndClampYoloThresholdsFromTextBoxes();
                RefreshYoloThresholdTextBoxes(conf, nms);
                SaveYoloInferenceConfig(conf, nms);
                detectionService.SetYoloInferenceThresholds(conf, nms);

                int totalDefects = 0;
                List<string> allResults = new List<string>();

                List<int> indicesToProcess = new List<int>();
                
                if (ImageListBox.SelectedItems.Count > 0)
                {
                    foreach (var selectedItem in ImageListBox.SelectedItems)
                    {
                        int index = ImageListBox.Items.IndexOf(selectedItem);
                        if (index >= 0)
                        {
                            indicesToProcess.Add(index);
                        }
                    }
                    UpdateStatus($"检测选中的 {indicesToProcess.Count} 张图片...");
                }
                else
                {
                    for (int i = 0; i < ImageListBox.Items.Count; i++)
                    {
                        indicesToProcess.Add(i);
                    }
                    UpdateStatus($"检测全部 {indicesToProcess.Count} 张图片...");
                }

                for (int idx = 0; idx < indicesToProcess.Count; idx++)
                {
                    int i = indicesToProcess[idx];
                    
                    while (isDetectionPaused)
                    {
                        await Task.Delay(100);
                    }

                    if (!isDetecting) break;

                    var item = ImageListBox.Items[i] as ListBoxItem;
                    if (item == null) continue;

                    string imagePath = GetImagePathFromItem(item);
                    if (string.IsNullOrEmpty(imagePath)) continue;

                    string fileName = System.IO.Path.GetFileName(imagePath);
                    UpdateStatus($"正在检测: {fileName} ({idx + 1}/{indicesToProcess.Count})");

                    var result = await detectionService.Detect(imagePath, Core.Enums.DetectionMethod.YOLO);
                    
                    detectionResultsCache[imagePath] = result;
                    totalProcessingYolo += result.ProcessingTime;
                    processedCountYolo++;
                    
                    if (result.Defects != null && result.Defects.Any())
                    {
                        totalDefects += result.Defects.Count;
                        foreach (var defect in result.Defects)
                        {
                            allResults.Add($"{fileName}: {defect.DefectTypeName} ({Math.Round(defect.Confidence * 100)}%)");
                        }
                    }
                    else
                    {
                        allResults.Add($"{fileName}: 未检测到缺陷");
                    }

                    if (i == ImageListBox.SelectedIndex)
                    {
                        DrawDetectionResults(result);
                    }

                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        DetectionResultsList.Items.Clear();
                        foreach (var res in allResults)
                        {
                            DetectionResultsList.Items.Add(res);
                        }
                    });
                }

                if (allResults.Count == 0)
                {
                    DetectionResultsList.Items.Add("未检测到任何缺陷");
                }

                defectCount = totalDefects;

                SaveDetectionResultsToXml();
                
                double overallAccuracy = CalculateOverallAccuracy();

                UpdateStatistics();
                UpdateProcessingTimeDisplay(totalProcessingYolo, processedCountYolo);
                
                string message = $"YOLO检测完成，共检测 {indicesToProcess.Count} 张图像，检测到 {totalDefects} 个缺陷\n检测结果已保存到 DetectionResults 文件夹";
                if (overallAccuracy >= 0)
                {
                    message += $"\n检测准确率: {overallAccuracy:F2}%";
                }
                MessageBox.Show(message, "检测完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                UpdateProcessingTimeDisplay(totalProcessingYolo, processedCountYolo);
                MessageBox.Show($"检测失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                isDetecting = false;
                isDetectionPaused = false;
                PauseDetectionButton.IsEnabled = false;
                PauseDetectionButton.Content = "暂停";
            }

            UpdateStatus("检测完成");
        }

        private string GetImagePathFromItem(ListBoxItem item)
        {
            if (item == null) return null;
            
            string fileName = item.Content.ToString();
            if (string.IsNullOrEmpty(fileName)) return null;

            if (imagePaths.ContainsKey(fileName))
            {
                return imagePaths[fileName];
            }

            return null;
        }

        private void DrawCachedDetectionResults(string imagePath)
        {
            if (detectionResultsCache.TryGetValue(imagePath, out var result))
            {
                DrawDetectionResults(result);
            }
        }

        private void SaveDetectionResultsToXml()
        {
            foreach (var kvp in detectionResultsCache)
            {
                string imagePath = kvp.Key;
                var result = kvp.Value;
                
                string imageDir = System.IO.Path.GetDirectoryName(imagePath);
                string detectionDir = System.IO.Path.Combine(imageDir, "DetectionResults");
                Directory.CreateDirectory(detectionDir);
                
                string fileName = System.IO.Path.GetFileNameWithoutExtension(imagePath);
                string xmlPath = System.IO.Path.Combine(detectionDir, fileName + "_detection.xml");
                
                string xmlContent = $@"<annotation>
  <folder>{System.IO.Path.GetFileName(imageDir)}</folder>
  <filename>{System.IO.Path.GetFileName(imagePath)}</filename>
  <path>{imagePath}</path>
";
                
                if (result.Defects != null)
                {
                    foreach (var defect in result.Defects)
                    {
                        xmlContent += $"  <object>\n    <name>{defect.DefectTypeName}</name>\n    <confidence>{defect.Confidence}</confidence>\n";
                        
                        if (defect.BoundingBox != null && defect.BoundingBox.Count >= 2)
                        {
                            double x1 = defect.BoundingBox[0].X;
                            double y1 = defect.BoundingBox[0].Y;
                            double x2 = defect.BoundingBox[1].X;
                            double y2 = defect.BoundingBox[1].Y;
                            
                            double xmin = Math.Min(x1, x2);
                            double ymin = Math.Min(y1, y2);
                            double xmax = Math.Max(x1, x2);
                            double ymax = Math.Max(y1, y2);
                            
                            xmlContent += $"    <bndbox>\n      <xmin>{xmin}</xmin>\n      <ymin>{ymin}</ymin>\n      <xmax>{xmax}</xmax>\n      <ymax>{ymax}</ymax>\n    </bndbox>\n";
                        }
                        xmlContent += "  </object>\n";
                    }
                }
                
                xmlContent += "</annotation>";
                File.WriteAllText(xmlPath, xmlContent);
            }
        }

        private double CalculateDetectionAccuracy(string imagePath, Core.Models.DetectionResult detectionResult)
        {
            int truePositives = 0;
            int falsePositives = 0;
            int falseNegatives = 0;

            if (annotations == null || annotations.Count == 0)
            {
                return -1;
            }

            if (detectionResult == null || detectionResult.Defects == null || !detectionResult.Defects.Any())
            {
                falseNegatives = annotations.Count;
                return 0;
            }

            foreach (var annotation in annotations)
            {
                bool matched = false;
                foreach (var detectedDefect in detectionResult.Defects)
                {
                    if (IoU(annotation, detectedDefect) > 0.5)
                    {
                        if (annotation.DefectType.Equals(detectedDefect.DefectTypeName, StringComparison.OrdinalIgnoreCase))
                        {
                            truePositives++;
                        }
                        matched = true;
                        break;
                    }
                }
                if (!matched)
                {
                    falseNegatives++;
                }
            }

            foreach (var detectedDefect in detectionResult.Defects)
            {
                bool matched = false;
                foreach (var annotation in annotations)
                {
                    if (IoU(annotation, detectedDefect) > 0.5)
                    {
                        matched = true;
                        break;
                    }
                }
                if (!matched)
                {
                    falsePositives++;
                }
            }

            int total = truePositives + falsePositives + falseNegatives;
            if (total == 0) return 0;

            return (double)truePositives / total * 100;
        }

        private double IoU(Annotation annotation, Core.Models.DetectedDefect detectedDefect)
        {
            if (annotation.Points.Count < 2 || detectedDefect.BoundingBox == null || detectedDefect.BoundingBox.Count < 2)
            {
                return 0;
            }

            double ax1 = Math.Min(annotation.Points[0].X, annotation.Points[1].X);
            double ay1 = Math.Min(annotation.Points[0].Y, annotation.Points[1].Y);
            double ax2 = Math.Max(annotation.Points[0].X, annotation.Points[1].X);
            double ay2 = Math.Max(annotation.Points[0].Y, annotation.Points[1].Y);

            double dx1 = detectedDefect.BoundingBox[0].X;
            double dy1 = detectedDefect.BoundingBox[0].Y;
            double dx2 = detectedDefect.BoundingBox[1].X;
            double dy2 = detectedDefect.BoundingBox[1].Y;

            double ix1 = Math.Max(ax1, dx1);
            double iy1 = Math.Max(ay1, dy1);
            double ix2 = Math.Min(ax2, dx2);
            double iy2 = Math.Min(ay2, dy2);

            if (ix2 <= ix1 || iy2 <= iy1) return 0;

            double intersection = (ix2 - ix1) * (iy2 - iy1);
            double areaA = (ax2 - ax1) * (ay2 - ay1);
            double areaD = Math.Abs(dx2 - dx1) * Math.Abs(dy2 - dy1);
            double union = areaA + areaD - intersection;

            return intersection / union;
        }

        private double CalculateOverallAccuracy()
        {
            double totalAccuracy = 0;
            int count = 0;

            foreach (var kvp in detectionResultsCache)
            {
                string imagePath = kvp.Key;
                var result = kvp.Value;

                string fileName = System.IO.Path.GetFileNameWithoutExtension(imagePath);
                string xmlFileName = fileName + ".xml";
                var imageDir = System.IO.Path.GetDirectoryName(imagePath);
                var resolvedVoc = PcbVocYoloDataset.ResolveVocRoot(imageDir ?? "");

                List<string> possiblePaths = new List<string>
                {
                    System.IO.Path.ChangeExtension(imagePath, ".xml"),
                    System.IO.Path.Combine(imageDir ?? "", "Annotations", xmlFileName),
                    System.IO.Path.Combine(resolvedVoc, "Annotations", xmlFileName)
                };

                bool hasAnnotation = false;
                foreach (string xmlPath in possiblePaths)
                {
                    if (File.Exists(xmlPath))
                    {
                        hasAnnotation = true;
                        break;
                    }
                }

                if (hasAnnotation)
                {
                    double accuracy = CalculateDetectionAccuracy(imagePath, result);
                    if (accuracy >= 0)
                    {
                        totalAccuracy += accuracy;
                        count++;
                    }
                }
            }

            if (count == 0) return -1;
            return totalAccuracy / count;
        }

        private void DrawDetectionResults(Core.Models.DetectionResult result)
        {
            // 先重画人工标注并清除画布上的旧检测框，避免多次检测或切换图像时框叠加
            DrawAnnotations();
            if (result == null || result.Defects == null || !result.Defects.Any()) return;

            double maxX = DisplayImage.Width;
            double maxY = DisplayImage.Height;

            foreach (var defect in result.Defects)
            {
                if (defect.BoundingBox != null && defect.BoundingBox.Count >= 2)
                {
                    double x1 = defect.BoundingBox[0].X;
                    double y1 = defect.BoundingBox[0].Y;
                    double x2 = defect.BoundingBox[1].X;
                    double y2 = defect.BoundingBox[1].Y;

                    x1 = Math.Max(0, Math.Min(maxX, x1));
                    y1 = Math.Max(0, Math.Min(maxY, y1));
                    x2 = Math.Max(0, Math.Min(maxX, x2));
                    y2 = Math.Max(0, Math.Min(maxY, y2));

                    double left = Math.Min(x1, x2) * zoomFactor;
                    double top = Math.Min(y1, y2) * zoomFactor;
                    double width = Math.Abs(x2 - x1) * zoomFactor;
                    double height = Math.Abs(y2 - y1) * zoomFactor;

                    if (width < 1 || height < 1) continue;

                    var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(defect.Color));
                    brush.Opacity = 0.7;

                    var rect = new Rectangle
                    {
                        Stroke = brush,
                        StrokeThickness = 2,
                        Fill = Brushes.Transparent,
                        Margin = new Thickness(left, top, 0, 0),
                        Width = width,
                        Height = height
                    };

                    ImageCanvas.Children.Add(rect);

                    var label = new TextBlock
                    {
                        Text = $"{defect.DefectTypeName} ({Math.Round(defect.Confidence * 100)}%)",
                        Foreground = brush,
                        Background = Brushes.Transparent,
                        FontSize = 12,
                        Margin = new Thickness(left, Math.Max(0, top - 20), 0, 0)
                    };

                    ImageCanvas.Children.Add(label);
                }
            }
        }

        private void ImagePreprocessing_Click(object sender, RoutedEventArgs e)
        {
            UpdateStatus("图像预处理");
            MessageBox.Show("图像预处理功能已启用", "工具", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void AnnotationStatistics_Click(object sender, RoutedEventArgs e)
        {
            UpdateStatus("标注统计");
            MessageBox.Show("标注统计功能已启用", "工具", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void Report_Click(object sender, RoutedEventArgs e)
        {
            UpdateStatus("生成检测报告");
            MessageBox.Show("检测报告功能已启用", "工具", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ShowManual_Click(object sender, RoutedEventArgs e)
        {
            UpdateStatus("打开使用手册");
            MessageBox.Show("使用手册功能已启用", "帮助", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ShowAbout_Click(object sender, RoutedEventArgs e)
        {
            UpdateStatus("关于系统");
            MessageBox.Show("PCB缺陷检测系统 v1.0.0\n\n基于WPF技术实现\n支持OpenCV、Halcon、YOLO三种检测方法", "关于", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void OpenImage_Click(object sender, RoutedEventArgs e)
        {
            UpdateStatus("打开图像");
            var dialog = new OpenFileDialog();
            dialog.Filter = "图像文件|*.jpg;*.jpeg;*.png;*.bmp";
            dialog.Multiselect = true;
            if (dialog.ShowDialog() == true)
            {
                foreach (string file in dialog.FileNames)
                {
                    string fileName = System.IO.Path.GetFileName(file);
                    if (!imagePaths.ContainsKey(fileName))
                    {
                        imagePaths.Add(fileName, file);
                        ImageListBox.Items.Add(new ListBoxItem { Content = fileName });
                    }
                }
                UpdateStatistics();
            }
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            UpdateStatus("选择文件夹");
            var dialog = new OpenFolderDialog();
            if (dialog.ShowDialog() == true)
            {
                string folderPath = dialog.FolderName;
                
                string jpegImagesPath = System.IO.Path.Combine(folderPath, "JPEGImages");
                if (Directory.Exists(jpegImagesPath))
                {
                    folderPath = jpegImagesPath;
                }
                
                string[] imageExtensions = { ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".gif" };
                string[] files = Directory.GetFiles(folderPath);
                
                foreach (string file in files)
                {
                    string ext = System.IO.Path.GetExtension(file).ToLower();
                    if (imageExtensions.Contains(ext))
                    {
                        string fileName = System.IO.Path.GetFileName(file);
                        if (!imagePaths.ContainsKey(fileName))
                        {
                            imagePaths.Add(fileName, file);
                            ImageListBox.Items.Add(new ListBoxItem { Content = fileName });
                        }
                    }
                }
                UpdateStatistics();
                MessageBox.Show($"已加载 {ImageListBox.Items.Count} 个图像文件", "加载完成", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (ImageListBox.SelectedItem != null)
            {
                ListBoxItem item = ImageListBox.SelectedItem as ListBoxItem;
                if (item != null && item.Content != null)
                {
                    string fileName = item.Content.ToString();
                    if (!string.IsNullOrEmpty(fileName) && imagePaths.TryGetValue(fileName, out string imagePath))
                    {
                        SaveAnnotations(imagePath);
                        UpdateStatus("标注已保存");
                        MessageBox.Show("标注保存成功", "保存", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            else
            {
                MessageBox.Show("请先选择图像", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (ImageListBox.SelectedItem != null)
            {
                ListBoxItem selectedItem = ImageListBox.SelectedItem as ListBoxItem;
                if (selectedItem != null && selectedItem.Content != null)
                {
                    string fileName = selectedItem.Content.ToString();
                    if (!string.IsNullOrEmpty(fileName))
                    {
                        imagePaths.Remove(fileName);
                        ImageListBox.Items.Remove(selectedItem);
                        
                        if (ImageListBox.SelectedItem == null)
                        {
                            DisplayImage.Source = null;
                            NoImageText.Visibility = Visibility.Visible;
                            DisplayImage.Visibility = Visibility.Collapsed;
                            annotations.Clear();
                            annotationCount = 0;
                            UpdateAnnotationList();
                            DrawAnnotations();
                        }
                        
                        UpdateStatistics();
                        UpdateStatus("删除图像");
                    }
                }
            }
        }

        private void PreviousImage_Click(object sender, RoutedEventArgs e)
        {
            if (ImageListBox.SelectedIndex > 0)
            {
                ImageListBox.SelectedIndex--;
                UpdateStatus("上一页");
            }
        }

        private void NextImage_Click(object sender, RoutedEventArgs e)
        {
            if (ImageListBox.SelectedIndex < ImageListBox.Items.Count - 1)
            {
                ImageListBox.SelectedIndex++;
                UpdateStatus("下一页");
            }
        }

        private void AddImages_Click(object sender, RoutedEventArgs e)
        {
            OpenImage_Click(sender, e);
        }

        private void RemoveImage_Click(object sender, RoutedEventArgs e)
        {
            Delete_Click(sender, e);
        }

        private void ImageListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ImageListBox.SelectedItem != null)
            {
                ListBoxItem item = ImageListBox.SelectedItem as ListBoxItem;
                if (item == null || item.Content == null) return;
                
                string fileName = item.Content.ToString();
                if (string.IsNullOrEmpty(fileName)) return;
                
                if (imagePaths.TryGetValue(fileName, out string imagePath))
                {
                    zoomFactor = 1.0;
                    ShowImage(imagePath);

                    if (detectionResultsCache.TryGetValue(imagePath, out var cachedResult))
                    {
                        DetectionResultsList.Items.Clear();
                        if (cachedResult.Defects != null && cachedResult.Defects.Any())
                        {
                            foreach (var defect in cachedResult.Defects)
                            {
                                DetectionResultsList.Items.Add($"{fileName}: {defect.DefectTypeName} ({Math.Round(defect.Confidence * 100)}%)");
                            }
                        }
                        else
                        {
                            DetectionResultsList.Items.Add($"{fileName}: 未检测到缺陷");
                        }
                    }
                }
                
                UpdateStatus($"当前图像: {fileName}");
            }
        }

        private void SelectToolBtn_Checked(object sender, RoutedEventArgs e)
        {
            if (sender == SelectToolBtn && RectToolBtn != null && PolygonToolBtn != null && PointToolBtn != null)
            {
                RectToolBtn.IsChecked = false;
                PolygonToolBtn.IsChecked = false;
                PointToolBtn.IsChecked = false;
                currentTool = AnnotationTool.Select;
            }
        }

        private void RectToolBtn_Checked(object sender, RoutedEventArgs e)
        {
            if (sender == RectToolBtn && SelectToolBtn != null && PolygonToolBtn != null && PointToolBtn != null)
            {
                SelectToolBtn.IsChecked = false;
                PolygonToolBtn.IsChecked = false;
                PointToolBtn.IsChecked = false;
                currentTool = AnnotationTool.Rect;
            }
        }

        private void PolygonToolBtn_Checked(object sender, RoutedEventArgs e)
        {
            if (sender == PolygonToolBtn && SelectToolBtn != null && RectToolBtn != null && PointToolBtn != null)
            {
                SelectToolBtn.IsChecked = false;
                RectToolBtn.IsChecked = false;
                PointToolBtn.IsChecked = false;
                currentTool = AnnotationTool.Polygon;
            }
        }

        private void PointToolBtn_Checked(object sender, RoutedEventArgs e)
        {
            if (sender == PointToolBtn && SelectToolBtn != null && RectToolBtn != null && PolygonToolBtn != null)
            {
                SelectToolBtn.IsChecked = false;
                RectToolBtn.IsChecked = false;
                PolygonToolBtn.IsChecked = false;
                currentTool = AnnotationTool.Point;
            }
        }

        private void SelectToolBtn_Unchecked(object sender, RoutedEventArgs e)
        {
        }

        private void RectToolBtn_Unchecked(object sender, RoutedEventArgs e)
        {
        }

        private void PolygonToolBtn_Unchecked(object sender, RoutedEventArgs e)
        {
        }

        private void PointToolBtn_Unchecked(object sender, RoutedEventArgs e)
        {
        }

        private void Undo_Click(object sender, RoutedEventArgs e)
        {
            if (annotationHistory.Count > 0)
            {
                annotations = annotationHistory.Pop();
                annotationCount = annotations.Count;
                UpdateAnnotationList();
                DrawAnnotations();
                UpdateStatistics();
                UpdateStatus("撤销成功");
            }
        }

        private void DeleteAnnotation_Click(object sender, RoutedEventArgs e)
        {
            int selectedCount = 0;
            if (AnnotationList.SelectedItem != null)
            {
                selectedCount = 1;
            }
            else
            {
                selectedCount = annotations.Where(a => a.IsSelected).Count();
            }

            bool deleteAll = selectedCount == 0;
            int totalToDelete = deleteAll ? annotations.Count : selectedCount;

            if (totalToDelete == 0)
            {
                MessageBox.Show("当前没有标注", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string message = deleteAll ? $"确定要删除全部 {totalToDelete} 个标注吗？" : $"确定要删除选中的 {totalToDelete} 个标注吗？";
            var result = MessageBox.Show(message, "确认删除", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes)
            {
                return;
            }

            SaveAnnotationHistory();

            if (deleteAll)
            {
                annotations.Clear();
                annotationCount = 0;
                UpdateStatus("所有标注已删除");
            }
            else if (AnnotationList.SelectedItem != null)
            {
                int selectedIndex = AnnotationList.SelectedIndex;
                if (selectedIndex >= 0 && selectedIndex < annotations.Count)
                {
                    annotations.RemoveAt(selectedIndex);
                    annotationCount--;
                    UpdateStatus("标注已删除");
                }
            }
            else
            {
                var selectedAnnotations = annotations.Where(a => a.IsSelected).ToList();
                foreach (var annotation in selectedAnnotations)
                {
                    annotations.Remove(annotation);
                    annotationCount--;
                }
                UpdateStatus("选中标注已删除");
            }

            UpdateAnnotationList();
            DrawAnnotations();
            UpdateStatistics();
        }

        private void ImageCanvas_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!isInAnnotationMode) return;

            if (e.RightButton == MouseButtonState.Pressed) return;

            System.Windows.Point pos = e.GetPosition(DisplayImage);
            
            if (DisplayImage.Source == null) return;

            double scaleX = DisplayImage.ActualWidth / ((BitmapImage)DisplayImage.Source).PixelWidth;
            double scaleY = DisplayImage.ActualHeight / ((BitmapImage)DisplayImage.Source).PixelHeight;
            
            System.Windows.Point actualPos = new System.Windows.Point(pos.X / scaleX / zoomFactor, pos.Y / scaleY / zoomFactor);

            switch (currentTool)
            {
                case AnnotationTool.Rect:
                    SaveAnnotationHistory();
                    currentAnnotation = new Annotation
                    {
                        Id = annotationIdCounter++,
                        Type = AnnotationType.Rect,
                        DefectType = GetSelectedDefectType()
                    };
                    currentAnnotation.Points.Add(actualPos);
                    dragStartPoint = actualPos;
                    isDrawing = true;
                    break;

                case AnnotationTool.Polygon:
                    if (currentAnnotation == null || currentAnnotation.Type != AnnotationType.Polygon)
                    {
                        SaveAnnotationHistory();
                        currentAnnotation = new Annotation
                        {
                            Id = annotationIdCounter++,
                            Type = AnnotationType.Polygon,
                            DefectType = GetSelectedDefectType()
                        };
                    }
                    currentAnnotation.Points.Add(actualPos);
                    DrawAnnotations();
                    break;

                case AnnotationTool.Point:
                    if (currentAnnotation == null || currentAnnotation.Type != AnnotationType.Point)
                    {
                        SaveAnnotationHistory();
                        currentAnnotation = new Annotation
                        {
                            Id = annotationIdCounter++,
                            Type = AnnotationType.Point,
                            DefectType = GetSelectedDefectType()
                        };
                    }
                    currentAnnotation.Points.Add(actualPos);
                    DrawAnnotations();
                    break;

                case AnnotationTool.Select:
                    foreach (var annotation in annotations)
                    {
                        annotation.IsSelected = false;
                    }
                    
                    Annotation hitAnnotation = FindAnnotationAtPosition(actualPos);
                    if (hitAnnotation != null)
                    {
                        hitAnnotation.IsSelected = true;
                        AnnotationList.SelectedIndex = annotations.IndexOf(hitAnnotation);
                        
                        int handleIndex = CheckResizeHandle(pos, hitAnnotation);
                        if (handleIndex >= 0)
                        {
                            isResizing = true;
                            resizeHandleIndex = handleIndex;
                            selectedPointIndex = -1;
                        }
                        else if (hitAnnotation.Type == AnnotationType.Point && selectedPointIndex >= 0)
                        {
                            isDragging = true;
                            isResizing = false;
                            resizeHandleIndex = -1;
                        }
                        else
                        {
                            isDragging = true;
                            isResizing = false;
                            resizeHandleIndex = -1;
                            selectedPointIndex = -1;
                        }
                    }
                    else
                    {
                        isDragging = false;
                        isResizing = false;
                        resizeHandleIndex = -1;
                        selectedPointIndex = -1;
                    }
                    DrawAnnotations();
                    break;
            }
        }

        private void ImageCanvas_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!isInAnnotationMode) return;

            if (currentTool == AnnotationTool.Polygon && currentAnnotation != null && currentAnnotation.Type == AnnotationType.Polygon)
            {
                if (currentAnnotation.Points.Count >= 3)
                {
                    SaveAnnotationHistory();
                    annotations.Add(currentAnnotation);
                    annotationCount++;
                    UpdateAnnotationList();
                    DrawAnnotations();
                    UpdateStatistics();
                    AutoSaveAnnotations();
                    currentAnnotation = null;
                    UpdateStatus("多边形已闭合");
                }
            }
            else if (currentTool == AnnotationTool.Point && currentAnnotation != null)
            {
                if (currentAnnotation.Type == AnnotationType.Point && currentAnnotation.Points.Count > 0)
                {
                    SaveAnnotationHistory();
                    annotations.Add(currentAnnotation);
                    annotationCount++;
                    UpdateAnnotationList();
                    DrawAnnotations();
                    UpdateStatistics();
                    AutoSaveAnnotations();
                    currentAnnotation = null;
                    UpdateStatus("点标注已完成");
                }
            }
        }

        private void AutoSaveAnnotations()
        {
            if (!string.IsNullOrEmpty(currentTaskPath) && !string.IsNullOrEmpty(currentImagePath))
            {
                try
                {
                    SaveAnnotations(currentImagePath);
                }
                catch { }
            }
        }

        private string GetSelectedDefectType()
        {
            if (DefectTypeList.SelectedItem != null)
            {
                ListBoxItem item = DefectTypeList.SelectedItem as ListBoxItem;
                if (item != null && item.Content != null)
                {
                    return item.Content.ToString();
                }
            }
            return "Unknown";
        }

        private Annotation FindAnnotationAtPosition(System.Windows.Point pos)
        {
            foreach (var annotation in annotations)
            {
                switch (annotation.Type)
                {
                    case AnnotationType.Rect:
                        if (annotation.Points.Count >= 2)
                        {
                            double xmin = Math.Min(annotation.Points[0].X, annotation.Points[1].X);
                            double ymin = Math.Min(annotation.Points[0].Y, annotation.Points[1].Y);
                            double xmax = Math.Max(annotation.Points[0].X, annotation.Points[1].X);
                            double ymax = Math.Max(annotation.Points[0].Y, annotation.Points[1].Y);
                            
                            if (pos.X >= xmin && pos.X <= xmax && pos.Y >= ymin && pos.Y <= ymax)
                            {
                                return annotation;
                            }
                        }
                        break;
                    
                    case AnnotationType.Polygon:
                        if (annotation.Points.Count >= 3 && IsPointInPolygon(pos, annotation.Points))
                        {
                            return annotation;
                        }
                        break;
                    
                    case AnnotationType.Point:
                        for (int i = 0; i < annotation.Points.Count; i++)
                        {
                            double dist = Math.Sqrt(Math.Pow(pos.X - annotation.Points[i].X, 2) + Math.Pow(pos.Y - annotation.Points[i].Y, 2));
                            if (dist < 15)
                            {
                                selectedPointIndex = i;
                                return annotation;
                            }
                        }
                        break;
                }
            }
            return null;
        }

        private bool IsPointInPolygon(System.Windows.Point point, List<System.Windows.Point> polygon)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                if (((polygon[i].Y > point.Y) != (polygon[j].Y > point.Y)) &&
                    (point.X < (polygon[j].X - polygon[i].X) * (point.Y - polygon[i].Y) / (polygon[j].Y - polygon[i].Y) + polygon[i].X))
                {
                    inside = !inside;
                }
            }
            return inside;
        }

        private int CheckResizeHandle(System.Windows.Point pos, Annotation annotation)
        {
            if (annotation.Type != AnnotationType.Rect || annotation.Points.Count < 2)
                return -1;

            double x = Math.Min(annotation.Points[0].X, annotation.Points[1].X);
            double y = Math.Min(annotation.Points[0].Y, annotation.Points[1].Y);
            double width = Math.Abs(annotation.Points[1].X - annotation.Points[0].X);
            double height = Math.Abs(annotation.Points[1].Y - annotation.Points[0].Y);

            double handleSize = 10;
            double scaleX = DisplayImage.ActualWidth / ((BitmapImage)DisplayImage.Source).PixelWidth;
            double scaleY = DisplayImage.ActualHeight / ((BitmapImage)DisplayImage.Source).PixelHeight;
            
            System.Windows.Point actualPos = new System.Windows.Point(pos.X / scaleX / zoomFactor, pos.Y / scaleY / zoomFactor);

            if (Math.Abs(actualPos.X - x) < handleSize && Math.Abs(actualPos.Y - y) < handleSize)
                return 0;
            if (Math.Abs(actualPos.X - (x + width)) < handleSize && Math.Abs(actualPos.Y - y) < handleSize)
                return 1;
            if (Math.Abs(actualPos.X - x) < handleSize && Math.Abs(actualPos.Y - (y + height)) < handleSize)
                return 2;
            if (Math.Abs(actualPos.X - (x + width)) < handleSize && Math.Abs(actualPos.Y - (y + height)) < handleSize)
                return 3;

            return -1;
        }

        private void ResizeAnnotation(Annotation annotation, System.Windows.Point newPos, int handleIndex)
        {
            if (annotation.Type != AnnotationType.Rect || annotation.Points.Count < 2)
                return;

            double x = Math.Min(annotation.Points[0].X, annotation.Points[1].X);
            double y = Math.Min(annotation.Points[0].Y, annotation.Points[1].Y);
            double width = Math.Abs(annotation.Points[1].X - annotation.Points[0].X);
            double height = Math.Abs(annotation.Points[1].Y - annotation.Points[0].Y);

            switch (handleIndex)
            {
                case 0:
                    annotation.Points[0] = new System.Windows.Point(newPos.X, newPos.Y);
                    break;
                case 1:
                    annotation.Points[1] = new System.Windows.Point(newPos.X, annotation.Points[0].Y);
                    annotation.Points[0] = new System.Windows.Point(x, y + height);
                    break;
                case 2:
                    annotation.Points[1] = new System.Windows.Point(annotation.Points[0].X, newPos.Y);
                    annotation.Points[0] = new System.Windows.Point(x + width, y);
                    break;
                case 3:
                    annotation.Points[1] = newPos;
                    break;
            }
        }

        private void ImageCanvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (!isInAnnotationMode) return;

            System.Windows.Point pos = e.GetPosition(DisplayImage);
            
            if (DisplayImage.Source == null) return;

            double scaleX = DisplayImage.ActualWidth / ((BitmapImage)DisplayImage.Source).PixelWidth;
            double scaleY = DisplayImage.ActualHeight / ((BitmapImage)DisplayImage.Source).PixelHeight;
            
            System.Windows.Point actualPos = new System.Windows.Point(pos.X / scaleX / zoomFactor, pos.Y / scaleY / zoomFactor);

            if (currentTool == AnnotationTool.Rect && currentAnnotation != null && dragStartPoint.HasValue && isDrawing)
            {
                if (currentAnnotation.Points.Count == 1)
                {
                    currentAnnotation.Points.Add(actualPos);
                }
                else
                {
                    currentAnnotation.Points[1] = actualPos;
                }
                DrawAnnotations();
            }

            if (currentTool == AnnotationTool.Polygon && currentAnnotation != null && currentAnnotation.Points.Count > 0)
            {
                DrawAnnotations();
            }

            if (e.LeftButton == MouseButtonState.Pressed && currentTool == AnnotationTool.Select && lastMousePos.HasValue)
            {
                double deltaX = pos.X - lastMousePos.Value.X;
                double deltaY = pos.Y - lastMousePos.Value.Y;
                
                if (isResizing && resizeHandleIndex >= 0)
                {
                    foreach (var annotation in annotations.Where(a => a.IsSelected))
                    {
                        ResizeAnnotation(annotation, actualPos, resizeHandleIndex);
                    }
                }
                else if (isDragging && selectedPointIndex >= 0)
                {
                    foreach (var annotation in annotations.Where(a => a.IsSelected))
                    {
                        if (selectedPointIndex < annotation.Points.Count)
                        {
                            annotation.Points[selectedPointIndex] = new System.Windows.Point(
                                annotation.Points[selectedPointIndex].X + deltaX / scaleX / zoomFactor,
                                annotation.Points[selectedPointIndex].Y + deltaY / scaleY / zoomFactor
                            );
                        }
                    }
                }
                else if (isDragging)
                {
                    foreach (var annotation in annotations.Where(a => a.IsSelected))
                    {
                        for (int i = 0; i < annotation.Points.Count; i++)
                        {
                            annotation.Points[i] = new System.Windows.Point(
                                annotation.Points[i].X + deltaX / scaleX / zoomFactor,
                                annotation.Points[i].Y + deltaY / scaleY / zoomFactor
                            );
                        }
                    }
                }
                DrawAnnotations();
            }
            
            lastMousePos = pos;
        }

        private void ImageCanvas_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!isInAnnotationMode) return;

            if (currentTool == AnnotationTool.Rect && currentAnnotation != null && currentAnnotation.Points.Count >= 2)
            {
                double width = Math.Abs(currentAnnotation.Points[1].X - currentAnnotation.Points[0].X);
                double height = Math.Abs(currentAnnotation.Points[1].Y - currentAnnotation.Points[0].Y);
                
                if (width > 5 && height > 5)
                {
                    annotations.Add(currentAnnotation);
                    annotationCount++;
                    UpdateAnnotationList();
                    DrawAnnotations();
                    UpdateStatistics();
                    AutoSaveAnnotations();
                }
                currentAnnotation = null;
            }

            isDrawing = false;
            isDragging = false;
            isResizing = false;
            resizeHandleIndex = -1;
            dragStartPoint = null;
            lastMousePos = null;
        }

        private void ImageCanvas_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (DisplayImage.Source == null) return;

            e.Handled = true;
            
            double delta = e.Delta > 0 ? 0.1 : -0.1;
            zoomFactor = Math.Max(0.1, Math.Min(3.0, zoomFactor + delta));
            
            DisplayImage.RenderTransform = new ScaleTransform(zoomFactor, zoomFactor);
            DrawAnnotations();
            
            UpdateStatus($"缩放: {Math.Round(zoomFactor * 100)}%");
        }

        private void DefectTypeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
        }

        private void AnnotationList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (AnnotationList.SelectedItem != null)
            {
                int selectedIndex = AnnotationList.SelectedIndex;
                foreach (var annotation in annotations)
                {
                    annotation.IsSelected = false;
                }
                if (selectedIndex >= 0 && selectedIndex < annotations.Count)
                {
                    annotations[selectedIndex].IsSelected = true;
                }
                DrawAnnotations();
            }
        }

        private void SetDefectColor_Click(object sender, RoutedEventArgs e)
        {
            if (DefectTypeList.SelectedItem != null)
            {
                ListBoxItem item = DefectTypeList.SelectedItem as ListBoxItem;
                if (item != null && item.Content != null)
                {
                    string defectType = item.Content.ToString();
                    Color currentColor = Colors.Blue;
                    defectColorMap.TryGetValue(defectType, out currentColor);
                    
                    var colorPicker = new ColorPickerDialog(currentColor);
                    colorPicker.Owner = this;
                    if (colorPicker.ShowDialog() == true)
                    {
                        defectColorMap[defectType] = colorPicker.SelectedColor;
                        DrawAnnotations();
                        SaveColorConfig();
                        UpdateStatus($"{defectType} 颜色已更新");
                    }
                }
            }
        }

        private void SaveColorConfig()
        {
            try
            {
                var configDir = System.IO.Path.GetDirectoryName(configFilePath);
                if (!Directory.Exists(configDir))
                {
                    Directory.CreateDirectory(configDir);
                }
                
                var lines = defectColorMap.Select(kv => $"{kv.Key}#{kv.Value.R:X2}{kv.Value.G:X2}{kv.Value.B:X2}").ToList();
                File.WriteAllLines(configFilePath, lines);
            }
            catch
            {
                // 保存失败时不报错
            }
        }

        private void LoadColorConfig()
        {
            try
            {
                if (File.Exists(configFilePath))
                {
                    var lines = File.ReadAllLines(configFilePath);
                    foreach (var line in lines)
                    {
                        var parts = line.Split('#');
                        if (parts.Length == 2 && parts[1].Length == 6)
                        {
                            try
                            {
                                byte r = System.Convert.ToByte(parts[1].Substring(0, 2), 16);
                                byte g = System.Convert.ToByte(parts[1].Substring(2, 2), 16);
                                byte b = System.Convert.ToByte(parts[1].Substring(4, 2), 16);
                                defectColorMap[parts[0]] = Color.FromRgb(r, g, b);
                            }
                            catch { }
                        }
                    }
                }
            }
            catch
            {
                // 加载失败时使用默认颜色
            }
        }
    }

    public class InputDialog : Window
    {
        public string InputText { get; set; } = "";

        public InputDialog(string title, string message)
        {
            Title = title;
            Width = 300;
            Height = 150;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var label = new Label { Content = message, Margin = new Thickness(10) };
            Grid.SetRow(label, 0);
            grid.Children.Add(label);

            var textBox = new TextBox { Margin = new Thickness(10), Width = 250 };
            textBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) DialogResult = true; };
            Grid.SetRow(textBox, 1);
            grid.Children.Add(textBox);

            var buttonPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10) };
            var okButton = new Button { Content = "确定", Width = 70, Margin = new Thickness(5, 0, 0, 0) };
            okButton.Click += (s, e) => { InputText = textBox.Text; DialogResult = true; };
            var cancelButton = new Button { Content = "取消", Width = 70 };
            cancelButton.Click += (s, e) => DialogResult = false;
            buttonPanel.Children.Add(cancelButton);
            buttonPanel.Children.Add(okButton);
            Grid.SetRow(buttonPanel, 2);
            grid.Children.Add(buttonPanel);

            Content = grid;
        }
    }
}
