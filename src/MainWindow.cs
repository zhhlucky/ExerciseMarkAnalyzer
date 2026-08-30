using ExerciseMarkAnalyzer.UI;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ExerciseMarkAnalyzer
{
    public sealed partial class MainWindow : Window
    {
        private Button _createTemplateButton;
        private Button _importFilesButton;
        private Button _importFolderButton;
        private Button _autoDetectButton;
        private Button _replaceReferenceButton;
        private Button _addRegionButton;
        private Button _deleteRegionButton;
        private Button _questionSettingsButton;
        private Button _saveTemplateButton;
        private Button _analyzeButton;
        private Button _cancelButton;
        private Button _exportButton;
        private Button _clearDataButton;

        private DataGrid _studentGrid;
        private DataGrid _questionGrid;
        private DataGrid _studentStatsGrid;
        private DataGrid _topGrid;
        private DataGrid _anomalyGrid;

        private Canvas _editorCanvas;
        private Image _editorImage;
        private Viewbox _editorViewbox;
        private Border _editorCard;
        private Border _emptyCard;
        private Border _galleryCard;
        private ScrollViewer _galleryScroll;
        private WrapPanel _galleryPanel;
        private Grid _workspaceHost;

        private TextBlock _templateSummary;
        private TextBlock _batchSummary;
        private TextBlock _statusTitle;
        private TextBlock _statusDetail;
        private TextBlock _statusPercent;
        private TextBlock _questionContext;
        private ProgressBar _progress;
        private TabControl _statsTabs;

        public MainWindow()
        {
            Title = "练习批改统计";
            // Keep the first launch fully inside common 1280×720 and
            // 1366×768 teacher-PC work areas. Larger screens still receive
            // the comfortable desktop layout.
            Width = Math.Min(
                1420,
                Math.Max(1024, SystemParameters.WorkArea.Width - 32));
            Height = Math.Min(
                860,
                Math.Max(640, SystemParameters.WorkArea.Height - 32));
            MinWidth = 1024;
            MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Palette.Window;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            AllowDrop = true;
            PreviewDragOver += OnPreviewDragOver;
            Drop += OnFilesDropped;

            Content = BuildShell();
            ShowEmptyWorkspace();
            InitializeLogic();
        }

        private UIElement BuildShell()
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(64) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(66) });

            var header = BuildHeader();
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            var body = new Grid { Margin = new Thickness(14, 0, 14, 12) };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(405) });

            var left = BuildImportPanel();
            Grid.SetColumn(left, 0);
            body.Children.Add(left);

            var center = BuildWorkspacePanel();
            Grid.SetColumn(center, 2);
            body.Children.Add(center);

            var right = BuildStatisticsPanel();
            Grid.SetColumn(right, 4);
            body.Children.Add(right);

            Grid.SetRow(body, 1);
            root.Children.Add(body);

            var footer = BuildFooter();
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);
            return root;
        }

        private UIElement BuildHeader()
        {
            var grid = new Grid
            {
                Background = Palette.Panel,
                Margin = new Thickness(0, 0, 0, 12)
            };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(18, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var badge = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(8),
                Background = Palette.Primary,
                Child = new TextBlock
                {
                    Text = "✓",
                    Foreground = Brushes.White,
                    FontSize = 22,
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            titleStack.Children.Add(badge);
            titleStack.Children.Add(new TextBlock
            {
                Text = "练习批改统计",
                FontSize = 19,
                FontWeight = FontWeights.Bold,
                Foreground = Palette.Text,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            });
            grid.Children.Add(titleStack);

            _templateSummary = UiFactory.Text(
                "尚未导入练习", 13, FontWeights.Normal, Palette.Muted);
            _templateSummary.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(_templateSummary, 1);
            grid.Children.Add(_templateSummary);

            var privacy = new Border
            {
                Background = Palette.SuccessSoft,
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 18, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = UiFactory.Text(
                    "● 仅在本机处理", 12, FontWeights.SemiBold, Palette.Success)
            };
            Grid.SetColumn(privacy, 2);
            grid.Children.Add(privacy);
            return grid;
        }

        private UIElement BuildImportPanel()
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var commands = new StackPanel();
            commands.Children.Add(UiFactory.Text(
                "素材与学生", 16, FontWeights.Bold, Palette.Text));
            commands.Children.Add(new TextBlock
            {
                Text = "竖版整页、卷头朝上；保持清晰，轻微歪斜可校正",
                Foreground = Palette.Muted,
                FontSize = 12,
                Margin = new Thickness(0, 4, 0, 12)
            });

            _createTemplateButton = UiFactory.Button(
                "批量导入练习（自动识别题号）", OnCreateTemplate, true);
            _importFilesButton = UiFactory.Button(
                "追加图片 / PDF（当前批次）", OnImportFiles, false);
            _importFolderButton = UiFactory.Button(
                "从文件夹新建批次", OnImportFolder, false);
            commands.Children.Add(_createTemplateButton);
            commands.Children.Add(_importFilesButton);
            commands.Children.Add(_importFolderButton);

            var commandCard = UiFactory.Card(commands);
            Grid.SetRow(commandCard, 0);
            root.Children.Add(commandCard);

            var dropPanel = new StackPanel
            {
                Margin = new Thickness(0, 9, 0, 9),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            dropPanel.Children.Add(UiFactory.Text(
                "拖入图片、PDF 或文件夹",
                12,
                FontWeights.SemiBold,
                Palette.Muted));
            _batchSummary = UiFactory.Text(
                "0 / 150 张",
                12,
                FontWeights.Normal,
                Palette.Muted);
            _batchSummary.HorizontalAlignment = HorizontalAlignment.Center;
            _batchSummary.Margin = new Thickness(0, 4, 0, 0);
            dropPanel.Children.Add(_batchSummary);
            var dropCard = new Border
            {
                Background = Palette.PrimarySoft,
                BorderBrush = Palette.Primary,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8),
                Margin = new Thickness(0, 10, 0, 10),
                Child = dropPanel
            };
            Grid.SetRow(dropCard, 1);
            root.Children.Add(dropCard);

            var listRoot = new Grid();
            listRoot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            listRoot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var listHeader = UiFactory.Text(
                "学生列表（可改名）", 13, FontWeights.SemiBold, Palette.Text);
            listHeader.Margin = new Thickness(2, 0, 0, 8);
            listRoot.Children.Add(listHeader);

            _studentGrid = UiFactory.DataGrid();
            _studentGrid.IsReadOnly = false;
            _studentGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "序号",
                Binding = new System.Windows.Data.Binding("Number"),
                Width = 48,
                IsReadOnly = true
            });
            _studentGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "学生",
                Binding = new System.Windows.Data.Binding("Name")
                {
                    UpdateSourceTrigger =
                        System.Windows.Data.UpdateSourceTrigger.PropertyChanged
                },
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
            _studentGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "状态",
                Binding = new System.Windows.Data.Binding("Status"),
                Width = 62,
                IsReadOnly = true
            });
            Grid.SetRow(_studentGrid, 1);
            listRoot.Children.Add(_studentGrid);

            var listCard = UiFactory.Card(listRoot);
            Grid.SetRow(listCard, 2);
            root.Children.Add(listCard);
            return root;
        }

        private UIElement BuildWorkspacePanel()
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var toolbar = new DockPanel
            {
                LastChildFill = false,
                Margin = new Thickness(0, 0, 0, 10)
            };
            var title = UiFactory.Text(
                "题区与识别预览", 16, FontWeights.Bold, Palette.Text);
            DockPanel.SetDock(title, Dock.Left);
            toolbar.Children.Add(title);

            var tools = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            _autoDetectButton = CompactButton("自动框题", OnAutoDetectQuestions);
            _replaceReferenceButton = CompactButton(
                "更换参考页", OnReplaceReferencePage);
            _addRegionButton = CompactButton("新增题框", OnAddQuestionRegion);
            _deleteRegionButton = CompactButton("删除题框", OnDeleteQuestionRegion);
            _questionSettingsButton = CompactButton(
                "题型/空格",
                OnQuestionSettings);
            _saveTemplateButton = CompactButton("保存题框", OnSaveTemplate);
            tools.Children.Add(_autoDetectButton);
            tools.Children.Add(_replaceReferenceButton);
            tools.Children.Add(_addRegionButton);
            tools.Children.Add(_deleteRegionButton);
            tools.Children.Add(_questionSettingsButton);
            tools.Children.Add(_saveTemplateButton);
            DockPanel.SetDock(tools, Dock.Right);
            toolbar.Children.Add(tools);
            Grid.SetRow(toolbar, 0);
            root.Children.Add(toolbar);

            _workspaceHost = new Grid();

            _editorCanvas = new Canvas
            {
                Background = Brushes.White,
                ClipToBounds = true
            };
            _editorImage = new Image
            {
                Stretch = Stretch.Fill,
                IsHitTestVisible = false
            };
            _editorCanvas.Children.Add(_editorImage);
            _editorViewbox = new Viewbox
            {
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.Both,
                Child = _editorCanvas
            };
            _editorCard = UiFactory.Card(_editorViewbox);

            _galleryPanel = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(2)
            };
            _galleryScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _galleryPanel
            };
            _galleryCard = UiFactory.Card(_galleryScroll);

            var emptyStack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 360
            };
            emptyStack.Children.Add(new TextBlock
            {
                Text = "▤",
                FontSize = 48,
                Foreground = Palette.Primary,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            emptyStack.Children.Add(UiFactory.Text(
                "直接导入已批改练习",
                18,
                FontWeights.Bold,
                Palette.Text));
            ((TextBlock)emptyStack.Children[1]).HorizontalAlignment =
                HorizontalAlignment.Center;
            var hint = UiFactory.Text(
                "无需空白标准卷。普通练习和A3都请竖版、卷头朝上拍完整页面；软件会检查方向与清晰度，并按“一、1、（1）”等题号自动划分题区。",
                13,
                FontWeights.Normal,
                Palette.Muted);
            hint.TextAlignment = TextAlignment.Center;
            hint.Margin = new Thickness(0, 8, 0, 14);
            emptyStack.Children.Add(hint);
            var start = UiFactory.Button(
                "批量导入练习（自动识别题号）", OnCreateTemplate, true);
            start.HorizontalAlignment = HorizontalAlignment.Center;
            start.MinWidth = 150;
            emptyStack.Children.Add(start);
            _emptyCard = UiFactory.Card(emptyStack);

            _workspaceHost.Children.Add(_emptyCard);
            Grid.SetRow(_workspaceHost, 1);
            root.Children.Add(_workspaceHost);

            var progressGrid = new Grid();
            progressGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });
            progressGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = GridLength.Auto
            });
            var progressText = new StackPanel();
            _statusTitle = UiFactory.Text(
                "等待导入", 13, FontWeights.SemiBold, Palette.Text);
            _statusDetail = UiFactory.Text(
                "识别会在后台运行，界面不会卡死",
                12,
                FontWeights.Normal,
                Palette.Muted);
            _statusDetail.Margin = new Thickness(0, 3, 0, 0);
            progressText.Children.Add(_statusTitle);
            progressText.Children.Add(_statusDetail);
            progressGrid.Children.Add(progressText);
            _statusPercent = UiFactory.Text(
                "0%", 17, FontWeights.Bold, Palette.Primary);
            _statusPercent.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(_statusPercent, 1);
            progressGrid.Children.Add(_statusPercent);

            _progress = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Height = 8,
                Margin = new Thickness(0, 10, 0, 0),
                Foreground = Palette.Primary,
                Background = Palette.Border
            };
            var progressRoot = new StackPanel();
            progressRoot.Children.Add(progressGrid);
            progressRoot.Children.Add(_progress);
            var progressCard = UiFactory.Card(progressRoot);
            progressCard.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(progressCard, 2);
            root.Children.Add(progressCard);
            return root;
        }

        private UIElement BuildStatisticsPanel()
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var header = new Grid { Margin = new Thickness(2, 0, 2, 8) };
            header.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(UiFactory.Text(
                "统计结果", 16, FontWeights.Bold, Palette.Text));
            _questionContext = UiFactory.Text(
                "尚未识别", 12, FontWeights.Normal, Palette.Muted);
            Grid.SetColumn(_questionContext, 1);
            header.Children.Add(_questionContext);
            root.Children.Add(header);

            _statsTabs = new TabControl
            {
                Background = Palette.Panel,
                BorderBrush = Palette.Border,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8)
            };
            _questionGrid = CreateQuestionGrid();
            _studentStatsGrid = CreateStudentStatsGrid();
            _topGrid = CreateTopGrid();
            _anomalyGrid = CreateAnomalyGrid();
            _statsTabs.Items.Add(Tab("每题统计", _questionGrid));
            _statsTabs.Items.Add(Tab("学生统计", _studentStatsGrid));
            _statsTabs.Items.Add(Tab("易错 TOP10", _topGrid));
            _statsTabs.Items.Add(Tab("异常", _anomalyGrid));
            Grid.SetRow(_statsTabs, 1);
            root.Children.Add(_statsTabs);
            return root;
        }

        private UIElement BuildFooter()
        {
            var grid = new Grid
            {
                Background = Palette.Panel,
                Margin = new Thickness(0)
            };
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hint = UiFactory.Text(
                "数据仅在本机处理；使用完可一键清空，原始照片不会被删除。",
                12,
                FontWeights.Normal,
                Palette.Muted);
            hint.Margin = new Thickness(18, 0, 0, 0);
            grid.Children.Add(hint);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 18, 0)
            };
            _cancelButton = UiFactory.Button("取消识别", OnCancelAnalysis, false);
            _cancelButton.Margin = new Thickness(0, 0, 8, 0);
            _cancelButton.Visibility = Visibility.Collapsed;
            _analyzeButton = UiFactory.Button("开始识别", OnStartAnalysis, true);
            _analyzeButton.Margin = new Thickness(0, 0, 8, 0);
            _exportButton = UiFactory.Button("导出 Excel", OnExport, false);
            _exportButton.Margin = new Thickness(0, 0, 8, 0);
            _clearDataButton = UiFactory.Button(
                "一键清空数据",
                OnClearLocalData,
                false);
            _clearDataButton.Margin = new Thickness(0);
            actions.Children.Add(_cancelButton);
            actions.Children.Add(_analyzeButton);
            actions.Children.Add(_exportButton);
            actions.Children.Add(_clearDataButton);
            Grid.SetColumn(actions, 1);
            grid.Children.Add(actions);
            return grid;
        }

        private DataGrid CreateQuestionGrid()
        {
            var grid = UiFactory.DataGrid();
            grid.Columns.Add(UiFactory.Column("题号", "QuestionLabel", 72));
            grid.Columns.Add(UiFactory.Column("正确", "CorrectCount", 54));
            grid.Columns.Add(UiFactory.Column("错误", "IncorrectCount", 54));
            grid.Columns.Add(UiFactory.Column("正确率", "AccuracyText", 72));
            grid.Columns.Add(UiFactory.Column("错误率", "ErrorRateText", 72));
            grid.SelectionChanged += OnQuestionSelected;
            return grid;
        }

        private DataGrid CreateStudentStatsGrid()
        {
            var grid = UiFactory.DataGrid();
            grid.Columns.Add(UiFactory.Column("学生", "StudentName", 120));
            grid.Columns.Add(UiFactory.Column("正确", "CorrectCount", 54));
            grid.Columns.Add(UiFactory.Column("错误", "IncorrectCount", 54));
            grid.Columns.Add(UiFactory.Column("正确率", "AccuracyText", 74));
            return grid;
        }

        private DataGrid CreateTopGrid()
        {
            var grid = UiFactory.DataGrid();
            grid.Columns.Add(UiFactory.Column("排名", "Rank", 50));
            grid.Columns.Add(UiFactory.Column("题号", "QuestionLabel", 90));
            grid.Columns.Add(UiFactory.Column("错误人数", "IncorrectCount", 70));
            grid.Columns.Add(UiFactory.Column("错误率", "ErrorRateText", 75));
            return grid;
        }

        private DataGrid CreateAnomalyGrid()
        {
            var grid = UiFactory.DataGrid();
            grid.Columns.Add(UiFactory.Column("学生", "StudentName", 95));
            grid.Columns.Add(UiFactory.Column("题号", "QuestionLabel", 65));
            grid.Columns.Add(UiFactory.Column("原因", "Reason", 185));
            grid.Columns.Add(UiFactory.Column("置信度", "ConfidenceText", 70));
            return grid;
        }

        private static TabItem Tab(string title, UIElement content)
        {
            return new TabItem
            {
                Header = title,
                Content = content,
                Padding = new Thickness(9, 5, 9, 5)
            };
        }

        private static Button CompactButton(string title, RoutedEventHandler handler)
        {
            var button = UiFactory.Button(title, handler, false);
            button.MinHeight = 30;
            button.Margin = new Thickness(6, 0, 0, 0);
            button.Padding = new Thickness(10, 4, 10, 4);
            button.FontSize = 12;
            return button;
        }

        private void ShowEmptyWorkspace()
        {
            _workspaceHost.Children.Clear();
            _workspaceHost.Children.Add(_emptyCard);
            SetTemplateToolsEnabled(false);
        }

        private void ShowTemplateWorkspace()
        {
            _workspaceHost.Children.Clear();
            _workspaceHost.Children.Add(_editorCard);
            SetTemplateToolsEnabled(true);
        }

        private void ShowQuestionGallery()
        {
            _workspaceHost.Children.Clear();
            _workspaceHost.Children.Add(_galleryCard);
        }

        private void SetTemplateToolsEnabled(bool enabled)
        {
            _autoDetectButton.IsEnabled = enabled;
            _replaceReferenceButton.IsEnabled = enabled;
            _addRegionButton.IsEnabled = enabled;
            _deleteRegionButton.IsEnabled = enabled;
            _questionSettingsButton.IsEnabled = enabled;
            _saveTemplateButton.IsEnabled = enabled;
        }

        private void SetProgress(string title, string detail, double percent)
        {
            percent = Math.Max(0, Math.Min(100, percent));
            _statusTitle.Text = title;
            _statusDetail.Text = detail;
            _statusPercent.Text = percent.ToString("0") + "%";
            _progress.Value = percent;
        }

        private void OnPreviewDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        // The implementation part of this partial class wires the following
        // handlers to the local import, alignment, recognition and export services.
        partial void OnCreateTemplate(object sender, RoutedEventArgs e);
        partial void OnImportFiles(object sender, RoutedEventArgs e);
        partial void OnImportFolder(object sender, RoutedEventArgs e);
        partial void OnAutoDetectQuestions(object sender, RoutedEventArgs e);
        partial void OnReplaceReferencePage(object sender, RoutedEventArgs e);
        partial void OnAddQuestionRegion(object sender, RoutedEventArgs e);
        partial void OnDeleteQuestionRegion(object sender, RoutedEventArgs e);
        partial void OnQuestionSettings(object sender, RoutedEventArgs e);
        partial void OnSaveTemplate(object sender, RoutedEventArgs e);
        partial void OnStartAnalysis(object sender, RoutedEventArgs e);
        partial void OnCancelAnalysis(object sender, RoutedEventArgs e);
        partial void OnExport(object sender, RoutedEventArgs e);
        partial void OnClearLocalData(object sender, RoutedEventArgs e);
        partial void OnFilesDropped(object sender, DragEventArgs e);
        partial void OnQuestionSelected(object sender, SelectionChangedEventArgs e);
    }
}
