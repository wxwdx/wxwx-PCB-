using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PCB_Detection_WPF.Shell
{
    public partial class ColorPickerDialog : Window
    {
        public Color SelectedColor { get; private set; }
        
        private bool updatingFromCode = false;
        private bool updatingFromSliders = false;

        public ColorPickerDialog(Color initialColor)
        {
            InitializeComponent();
            SelectedColor = initialColor;
            InitializeColors();
            UpdateColorPreview();
        }

        private void InitializeColors()
        {
            // 设置初始颜色到滑块
            RSlider.Value = SelectedColor.R;
            GSlider.Value = SelectedColor.G;
            BSlider.Value = SelectedColor.B;
            
            // 设置颜色代码
            ColorCodeTextBox.Text = $"#{SelectedColor.R:X2}{SelectedColor.G:X2}{SelectedColor.B:X2}";
            
            // 添加预设颜色
            var presetColors = new Color[]
            {
                Colors.Red, Colors.Green, Colors.Blue, Colors.Yellow,
                Colors.Cyan, Colors.Magenta, Colors.Orange, Colors.Purple,
                Colors.Pink, Colors.Brown, Colors.Gray, Colors.Black,
                Colors.White, Colors.LightGray, Colors.DarkGray, Colors.LightBlue,
                Colors.LightGreen, Colors.LightYellow, Colors.LightCoral, Colors.LightSalmon,
                Colors.DarkRed, Colors.DarkGreen, Colors.DarkBlue, Colors.DarkOrange,
                Colors.Gold, Colors.Silver, Colors.Turquoise, Colors.Violet,
                Colors.Indigo, Colors.Olive, Colors.Maroon, Colors.Teal,
                Colors.Navy, Colors.Aqua, Colors.Lime, Colors.Fuchsia
            };
            
            foreach (var color in presetColors)
            {
                var rect = new Rectangle
                {
                    Width = 30,
                    Height = 30,
                    Fill = new SolidColorBrush(color),
                    Stroke = Brushes.Black,
                    StrokeThickness = 1,
                    Margin = new Thickness(2),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                
                var currentColor = color;
                rect.MouseLeftButtonDown += (s, e) =>
                {
                    SelectedColor = currentColor;
                    RSlider.Value = currentColor.R;
                    GSlider.Value = currentColor.G;
                    BSlider.Value = currentColor.B;
                    ColorCodeTextBox.Text = $"#{currentColor.R:X2}{currentColor.G:X2}{currentColor.B:X2}";
                    UpdateColorPreview();
                };
                
                ColorPalette.Children.Add(rect);
            }
        }

        private void UpdateColorPreview()
        {
            ColorPreview.Fill = new SolidColorBrush(SelectedColor);
            RValueText.Text = SelectedColor.R.ToString();
            GValueText.Text = SelectedColor.G.ToString();
            BValueText.Text = SelectedColor.B.ToString();
        }

        private void RgbSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (updatingFromCode) return;
            
            updatingFromSliders = true;
            SelectedColor = Color.FromRgb((byte)RSlider.Value, (byte)GSlider.Value, (byte)BSlider.Value);
            ColorCodeTextBox.Text = $"#{SelectedColor.R:X2}{SelectedColor.G:X2}{SelectedColor.B:X2}";
            UpdateColorPreview();
            updatingFromSliders = false;
        }

        private void ColorCodeTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (updatingFromSliders) return;
            
            var text = ColorCodeTextBox.Text.Trim();
            if (text.StartsWith("#"))
            {
                text = text.Substring(1);
            }
            
            if (text.Length == 6)
            {
                try
                {
                    updatingFromCode = true;
                    byte r = System.Convert.ToByte(text.Substring(0, 2), 16);
                    byte g = System.Convert.ToByte(text.Substring(2, 2), 16);
                    byte b = System.Convert.ToByte(text.Substring(4, 2), 16);
                    SelectedColor = Color.FromRgb(r, g, b);
                    RSlider.Value = r;
                    GSlider.Value = g;
                    BSlider.Value = b;
                    UpdateColorPreview();
                    updatingFromCode = false;
                }
                catch
                {
                    updatingFromCode = false;
                }
            }
        }

        private void ApplyColorCode_Click(object sender, RoutedEventArgs e)
        {
            ColorCodeTextBox_TextChanged(sender, null);
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
