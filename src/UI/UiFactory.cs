using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ExerciseMarkAnalyzer.UI
{
    internal static class Palette
    {
        public static readonly Brush Window = Brush("#F4F6FA");
        public static readonly Brush Panel = Brush("#FFFFFF");
        public static readonly Brush Border = Brush("#E3E8F0");
        public static readonly Brush Text = Brush("#172033");
        public static readonly Brush Muted = Brush("#667085");
        public static readonly Brush Primary = Brush("#2F6FED");
        public static readonly Brush PrimarySoft = Brush("#EAF0FF");
        public static readonly Brush Success = Brush("#168A62");
        public static readonly Brush SuccessSoft = Brush("#E8F7F1");
        public static readonly Brush Danger = Brush("#D94A54");
        public static readonly Brush DangerSoft = Brush("#FDECEF");
        public static readonly Brush Warning = Brush("#D4860B");
        public static readonly Brush WarningSoft = Brush("#FFF5DD");

        private static Brush Brush(string hex)
        {
            var brush = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
    }

    internal static class UiFactory
    {
        public static Border Card(UIElement child)
        {
            return new Border
            {
                Background = Palette.Panel,
                BorderBrush = Palette.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14),
                Child = child
            };
        }

        public static TextBlock Text(
            string value,
            double size,
            FontWeight weight,
            Brush color)
        {
            return new TextBlock
            {
                Text = value,
                FontSize = size,
                FontWeight = weight,
                Foreground = color,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static Button Button(
            string text,
            RoutedEventHandler handler,
            bool primary)
        {
            var button = new Button
            {
                Content = text,
                MinHeight = 38,
                Padding = new Thickness(14, 7, 14, 7),
                Margin = new Thickness(0, 0, 0, 8),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = primary ? Palette.Primary : Palette.Panel,
                Foreground = primary ? Brushes.White : Palette.Text,
                BorderBrush = primary ? Palette.Primary : Palette.Border,
                BorderThickness = new Thickness(1)
            };
            if (handler != null)
                button.Click += handler;
            return button;
        }

        public static Separator Separator()
        {
            return new Separator
            {
                Margin = new Thickness(0, 8, 0, 12),
                Background = Palette.Border
            };
        }

        public static DataGrid DataGrid()
        {
            var grid = new DataGrid
            {
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                CanUserResizeRows = false,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HorizontalGridLinesBrush = Palette.Border,
                VerticalGridLinesBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                RowBackground = Brushes.White,
                AlternatingRowBackground = (Brush)new SolidColorBrush(
                    Color.FromRgb(249, 250, 252)),
                HeadersVisibility = DataGridHeadersVisibility.Column,
                SelectionMode = DataGridSelectionMode.Single,
                SelectionUnit = DataGridSelectionUnit.FullRow,
                IsReadOnly = true
            };
            grid.ColumnHeaderHeight = 34;
            grid.RowHeight = 34;
            return grid;
        }

        public static DataGridTextColumn Column(
            string header,
            string path,
            double width)
        {
            return new DataGridTextColumn
            {
                Header = header,
                Binding = new System.Windows.Data.Binding(path),
                Width = width
            };
        }

        public static void SetToolTip(FrameworkElement element, string text)
        {
            ToolTipService.SetToolTip(element, text);
        }
    }
}
