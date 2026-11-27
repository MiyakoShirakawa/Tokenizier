using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Bridge.IstaManualAuth
{
    internal static class BrandHeader
    {
        internal static FrameworkElement Create()
        {
            StackPanel brands = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            brands.Children.Add(Logo(Bmw(), 22, 22, "BMW"));
            brands.Children.Add(Divider());
            brands.Children.Add(Logo(Mini(), 42, 22, "MINI"));
            brands.Children.Add(Divider());
            brands.Children.Add(Logo(RollsRoyce(), 17, 22, "Rolls-Royce"));
            return brands;
        }

        private static FrameworkElement Logo(DrawingImage source, double width, double height, string name)
        {
            Image logo = new Image {
                Source = source, Width = width, Height = height,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(logo, name);
            return logo;
        }

        private static FrameworkElement Divider()
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(0x3B, 0x53, 0x6E));
            brush.Freeze();
            return new Border {
                Width = 1, Height = 14, Margin = new Thickness(8, 0, 8, 0),
                Background = brush,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static DrawingImage Bmw()
        {
            DrawingGroup group = new DrawingGroup();
            using (DrawingContext drawing = group.Open()) {
                drawing.DrawEllipse(null, new Pen(Brushes.White, 1.8), new Point(32, 32), 29, 29);
                drawing.DrawEllipse(null, new Pen(Brushes.White, 1.2), new Point(32, 32), 17.5, 17.5);
                drawing.DrawGeometry(Brushes.White, null,
                    Geometry.Parse("M32,32 L32,14.5 A17.5,17.5 0 0 0 14.5,32 Z"));
                drawing.DrawGeometry(Brushes.White, null,
                    Geometry.Parse("M32,32 L32,49.5 A17.5,17.5 0 0 0 49.5,32 Z"));
                Letter(drawing, "B", 18, 14.5, -34);
                Letter(drawing, "M", 32, 9.5, 0);
                Letter(drawing, "W", 46, 14.5, 34);
            }
            return Freeze(group);
        }

        private static void Letter(DrawingContext drawing, string letter, double x, double y, double rotation)
        {
            FormattedText text = Text(letter, "Arial", 9.5, FontWeights.Bold);
            drawing.PushTransform(new RotateTransform(rotation, x, y));
            drawing.DrawGeometry(Brushes.White, null,
                text.BuildGeometry(new Point(x - text.Width / 2, y - text.Height / 2)));
            drawing.Pop();
        }

        private static DrawingImage Mini()
        {
            DrawingGroup group = new DrawingGroup();
            using (DrawingContext drawing = group.Open()) {
                Pen line = new Pen(Brushes.White, 3.2);
                drawing.DrawEllipse(null, line, new Point(100, 47), 34, 34);
                drawing.DrawGeometry(null, line, Geometry.Parse(
                    "M6,25 L74,25 M17,40 L66,40 M28,55 L67,55 M39,70 L75,70 " +
                    "M126,25 L194,25 M134,40 L183,40 M133,55 L172,55 M125,70 L161,70"));
                FormattedText text = Text("MINI", "Arial", 25, FontWeights.Normal);
                drawing.DrawGeometry(Brushes.White, null,
                    text.BuildGeometry(new Point(100 - text.Width / 2, 47 - text.Height / 2)));
            }
            return Freeze(group);
        }

        private static DrawingImage RollsRoyce()
        {
            DrawingGroup group = new DrawingGroup();
            using (DrawingContext drawing = group.Open()) {
                Pen line = new Pen(Brushes.White, 1.3);
                drawing.DrawRectangle(null, line, new Rect(3, 2, 54, 78));
                drawing.DrawLine(line, new Point(3, 18), new Point(57, 18));
                drawing.DrawLine(line, new Point(3, 64), new Point(57, 64));
                Centered(drawing, "ROLLS", "Times New Roman", 11, FontWeights.Bold, 30, 3);
                Centered(drawing, "ROYCE", "Times New Roman", 11, FontWeights.Bold, 30, 65);
                FormattedText letter = Text("R", "Times New Roman", 49, FontWeights.Normal);
                drawing.DrawGeometry(Brushes.White, null, letter.BuildGeometry(new Point(11, 13)));
                drawing.DrawGeometry(Brushes.White, null, letter.BuildGeometry(new Point(21, 19)));
            }
            return Freeze(group);
        }

        private static void Centered(DrawingContext drawing, string value, string font,
            double size, FontWeight weight, double center, double top)
        {
            FormattedText text = Text(value, font, size, weight);
            drawing.DrawGeometry(Brushes.White, null,
                text.BuildGeometry(new Point(center - text.Width / 2, top)));
        }

        private static FormattedText Text(string value, string font, double size, FontWeight weight)
        {
            return new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(font), FontStyles.Normal, weight, FontStretches.Normal),
                size, Brushes.White, 1.0);
        }

        private static DrawingImage Freeze(DrawingGroup group)
        {
            group.Freeze();
            DrawingImage image = new DrawingImage(group);
            image.Freeze();
            return image;
        }
    }
}
