using ExerciseMarkAnalyzer.Core;
using ExerciseMarkAnalyzer.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;
using Bitmap = System.Drawing.Bitmap;

namespace ExerciseMarkAnalyzer
{
    public sealed partial class MainWindow
    {
        private QuestionRegion _selectedRegion;
        private Border _selectedRegionVisual;
        private Border _dragRegionVisual;
        private QuestionRegion _dragRegion;
        private bool _dragIsResize;
        private Point _dragStart;
        private Rect _dragOriginal;

        private bool _addRegionMode;
        private bool _addAnswerAreaMode;
        private QuestionRegion _answerAreaParent;
        private bool _drawingRegion;
        private Point _newRegionStart;
        private Border _newRegionVisual;

        private void InitializeEditor()
        {
            _editorCanvas.MouseLeftButtonDown += OnEditorMouseDown;
            _editorCanvas.MouseMove += OnEditorMouseMove;
            _editorCanvas.MouseLeftButtonUp += OnEditorMouseUp;
            _editorCanvas.MouseLeave += OnEditorMouseLeave;
        }

        private void RenderTemplateEditor()
        {
            if (_template == null || _templateBitmap == null)
            {
                ShowEmptyWorkspace();
                return;
            }

            var width = _template.ReferencePixelWidth > 0
                ? _template.ReferencePixelWidth
                : _templateBitmap.Width;
            var height = _template.ReferencePixelHeight > 0
                ? _template.ReferencePixelHeight
                : _templateBitmap.Height;
            _editorCanvas.Width = width;
            _editorCanvas.Height = height;
            _editorImage.Width = width;
            _editorImage.Height = height;
            _editorImage.Source = BitmapToSource(_templateBitmap);
            Canvas.SetLeft(_editorImage, 0);
            Canvas.SetTop(_editorImage, 0);

            _editorCanvas.Children.Clear();
            _editorCanvas.Children.Add(_editorImage);
            _selectedRegion = null;
            _selectedRegionVisual = null;

            var visibleRegions = _templateRequiresRepair
                ? Enumerable.Empty<QuestionRegion>()
                : _template.Questions
                    .Where(item =>
                        item != null && item.Enabled)
                    .OrderBy(item => item.SortOrder);
            foreach (var region in visibleRegions)
            {
                _editorCanvas.Children.Add(CreateRegionVisual(region));
                if (region.EvaluationMode ==
                    QuestionEvaluationMode.WholeQuestion)
                {
                    continue;
                }
                foreach (QuestionRegion answerArea in
                    QuestionEvaluationService
                        .GetEnabledAnswerAreas(region))
                {
                    _editorCanvas.Children.Add(
                        CreateRegionVisual(answerArea));
                }
            }
            ShowTemplateWorkspace();
            UpdateSummaryText();
        }

        private Border CreateRegionVisual(QuestionRegion region)
        {
            var bounds = region.Bounds.Clamp();
            var width = _editorCanvas.Width;
            var height = _editorCanvas.Height;
            var borderSize = Math.Max(2.5, width / 600.0);
            var visual = new Border
            {
                Width = Math.Max(20, bounds.Width * width),
                Height = Math.Max(20, bounds.Height * height),
                BorderBrush = region.IsAnswerArea
                    ? Palette.Success
                    : Palette.Primary,
                BorderThickness = new Thickness(borderSize),
                Background = region.IsAnswerArea
                    ? new SolidColorBrush(
                        Color.FromArgb(28, 22, 163, 74))
                    : new SolidColorBrush(
                        Color.FromArgb(22, 47, 111, 237)),
                CornerRadius = new CornerRadius(Math.Max(3, width / 450.0)),
                Cursor = Cursors.SizeAll,
                Tag = region,
                ToolTip = "拖动：移动题框；拖右下角：缩放"
            };
            Canvas.SetLeft(visual, bounds.X * width);
            Canvas.SetTop(visual, bounds.Y * height);

            var grid = new Grid();
            var label = new Border
            {
                Background = region.IsAnswerArea
                    ? Palette.Success
                    : Palette.Primary,
                CornerRadius = new CornerRadius(0, 0, 5, 0),
                Padding = new Thickness(
                    Math.Max(5, width / 250.0),
                    Math.Max(2, width / 600.0),
                    Math.Max(5, width / 250.0),
                    Math.Max(2, width / 600.0)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = region.IsAnswerArea
                        ? GetAnswerAreaLabel(region)
                        : string.IsNullOrWhiteSpace(
                            region.DisplayName)
                            ? "第" + region.Number + "题"
                            : region.DisplayName,
                    Foreground = Brushes.White,
                    FontSize = region.IsAnswerArea
                        ? Math.Max(14, width / 62.0)
                        : Math.Max(18, width / 48.0),
                    FontWeight = FontWeights.Bold
                }
            };
            grid.Children.Add(label);
            var handleSize = Math.Max(18, width / 50.0);
            var handle = new Border
            {
                Width = handleSize,
                Height = handleSize,
                Background = region.IsAnswerArea
                    ? Palette.Success
                    : Palette.Primary,
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(Math.Max(1, width / 1000.0)),
                CornerRadius = new CornerRadius(handleSize / 2),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -handleSize / 3, -handleSize / 3),
                IsHitTestVisible = false
            };
            grid.Children.Add(handle);
            visual.Child = grid;
            visual.MouseLeftButtonDown += OnRegionMouseDown;
            return visual;
        }

        private static string GetAnswerAreaLabel(
            QuestionRegion region)
        {
            if (region == null)
            {
                return "空格";
            }
            return region.SortOrder > 0
                ? "空" + region.SortOrder
                : "空格";
        }

        private static void ApplyNormalRegionStyle(
            Border visual,
            QuestionRegion region)
        {
            if (visual == null)
            {
                return;
            }
            bool answerArea =
                region != null && region.IsAnswerArea;
            visual.BorderBrush = answerArea
                ? Palette.Success
                : Palette.Primary;
            visual.Background = answerArea
                ? new SolidColorBrush(
                    Color.FromArgb(28, 22, 163, 74))
                : new SolidColorBrush(
                    Color.FromArgb(22, 47, 111, 237));
        }

        private void OnRegionMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_busy)
                return;
            var visual = sender as Border;
            var region = visual == null ? null : visual.Tag as QuestionRegion;
            if (visual == null || region == null)
                return;

            SelectRegion(region, visual);
            var local = e.GetPosition(visual);
            var threshold = Math.Max(24, _editorCanvas.Width / 42.0);
            _dragIsResize =
                local.X >= visual.ActualWidth - threshold &&
                local.Y >= visual.ActualHeight - threshold;
            _dragRegionVisual = visual;
            _dragRegion = region;
            _dragStart = e.GetPosition(_editorCanvas);
            _dragOriginal = new Rect(
                Canvas.GetLeft(visual),
                Canvas.GetTop(visual),
                visual.ActualWidth,
                visual.ActualHeight);
            _editorCanvas.CaptureMouse();
            e.Handled = true;
        }

        private void SelectRegion(QuestionRegion region, Border visual)
        {
            if (_selectedRegionVisual != null)
            {
                ApplyNormalRegionStyle(
                    _selectedRegionVisual,
                    _selectedRegionVisual.Tag as
                        QuestionRegion);
            }
            _selectedRegion = region;
            _selectedRegionVisual = visual;
            if (visual != null)
            {
                visual.BorderBrush = Palette.Warning;
                visual.Background =
                    new SolidColorBrush(Color.FromArgb(34, 212, 134, 11));
            }
        }

        private void OnEditorMouseDown(object sender, MouseButtonEventArgs e)
        {
            if ((!_addRegionMode &&
                 !_addAnswerAreaMode) ||
                _busy ||
                e.ChangedButton != MouseButton.Left)
                return;
            if (e.OriginalSource != _editorCanvas &&
                e.OriginalSource != _editorImage)
                return;

            _drawingRegion = true;
            _newRegionStart = ClampPoint(e.GetPosition(_editorCanvas));
            _newRegionVisual = new Border
            {
                BorderBrush = _addAnswerAreaMode
                    ? Palette.Success
                    : Palette.Warning,
                BorderThickness = new Thickness(
                    Math.Max(2.5, _editorCanvas.Width / 600.0)),
                Background = _addAnswerAreaMode
                    ? new SolidColorBrush(
                        Color.FromArgb(
                            30, 22, 163, 74))
                    : new SolidColorBrush(
                        Color.FromArgb(
                            34, 212, 134, 11)),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(_newRegionVisual, _newRegionStart.X);
            Canvas.SetTop(_newRegionVisual, _newRegionStart.Y);
            _editorCanvas.Children.Add(_newRegionVisual);
            _editorCanvas.CaptureMouse();
            e.Handled = true;
        }

        private void OnEditorMouseMove(object sender, MouseEventArgs e)
        {
            var point = ClampPoint(e.GetPosition(_editorCanvas));
            if (_dragRegionVisual != null && _dragRegion != null)
            {
                var dx = point.X - _dragStart.X;
                var dy = point.Y - _dragStart.Y;
                if (_dragIsResize)
                {
                    var minimum = Math.Max(28, _editorCanvas.Width * 0.025);
                    _dragRegionVisual.Width = Math.Max(
                        minimum,
                        Math.Min(
                            _editorCanvas.Width - _dragOriginal.X,
                            _dragOriginal.Width + dx));
                    _dragRegionVisual.Height = Math.Max(
                        minimum,
                        Math.Min(
                            _editorCanvas.Height - _dragOriginal.Y,
                            _dragOriginal.Height + dy));
                }
                else
                {
                    Canvas.SetLeft(
                        _dragRegionVisual,
                        Math.Max(
                            0,
                            Math.Min(
                                _editorCanvas.Width - _dragOriginal.Width,
                                _dragOriginal.X + dx)));
                    Canvas.SetTop(
                        _dragRegionVisual,
                        Math.Max(
                            0,
                            Math.Min(
                                _editorCanvas.Height - _dragOriginal.Height,
                                _dragOriginal.Y + dy)));
                }
                e.Handled = true;
                return;
            }

            if (_drawingRegion && _newRegionVisual != null)
            {
                var left = Math.Min(_newRegionStart.X, point.X);
                var top = Math.Min(_newRegionStart.Y, point.Y);
                _newRegionVisual.Width = Math.Abs(point.X - _newRegionStart.X);
                _newRegionVisual.Height = Math.Abs(point.Y - _newRegionStart.Y);
                Canvas.SetLeft(_newRegionVisual, left);
                Canvas.SetTop(_newRegionVisual, top);
                e.Handled = true;
            }
        }

        private void OnEditorMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragRegionVisual != null && _dragRegion != null)
            {
                UpdateRegionFromVisual(_dragRegion, _dragRegionVisual);
                _dragRegionVisual = null;
                _dragRegion = null;
                _editorCanvas.ReleaseMouseCapture();
                SaveCurrentTemplate();
                e.Handled = true;
                return;
            }

            if (_drawingRegion && _newRegionVisual != null)
            {
                _drawingRegion = false;
                _editorCanvas.ReleaseMouseCapture();
                var width = _newRegionVisual.Width;
                var height = _newRegionVisual.Height;
                if (width >= Math.Max(28, _editorCanvas.Width * 0.02) &&
                    height >= Math.Max(28, _editorCanvas.Height * 0.015))
                {
                    if (_addAnswerAreaMode)
                    {
                        CompleteNewAnswerArea(
                            width,
                            height);
                        _newRegionVisual = null;
                        _drawingRegion = false;
                        _addAnswerAreaMode = false;
                        _answerAreaParent = null;
                        _editorCanvas.Cursor = Cursors.Arrow;
                        _questionSettingsButton.Content =
                            "题型/空格";
                        e.Handled = true;
                        return;
                    }
                    var rebuildingInvalidTemplate =
                        _templateRequiresRepair;
                    if (rebuildingInvalidTemplate)
                    {
                        _template.Questions.Clear();
                        if (_batch != null)
                        {
                            ResetBatchRecognitionForReferenceChange(
                                _batch);
                            ClearStatistics();
                            RefreshStudentRows();
                        }
                    }
                    var next = _template.Questions.Count + 1;
                    var manualIndex = 1;
                    var useNumericSequence =
                        rebuildingInvalidTemplate ||
                        (_template.Questions.Count > 0 &&
                         _template.Questions.All(item =>
                         {
                             int parsed;
                             return item != null &&
                                 int.TryParse(
                                     item.Number,
                                     out parsed);
                         }));
                    var manualLabel = useNumericSequence
                        ? next.ToString()
                        : "补充" + manualIndex;
                    while (!useNumericSequence &&
                        _template.Questions.Any(item =>
                            string.Equals(
                                item.Number,
                                manualLabel,
                                StringComparison.OrdinalIgnoreCase)))
                    {
                        manualIndex++;
                        manualLabel = "补充" + manualIndex;
                    }
                    var region = new QuestionRegion
                    {
                        Number = manualLabel,
                        DisplayName = useNumericSequence
                            ? "第" + manualLabel + "题"
                            : manualLabel,
                        SortOrder = next,
                        Bounds = new NormalizedRectangle(
                            Canvas.GetLeft(_newRegionVisual) / _editorCanvas.Width,
                            Canvas.GetTop(_newRegionVisual) / _editorCanvas.Height,
                            width / _editorCanvas.Width,
                            height / _editorCanvas.Height).Clamp(),
                        Enabled = true
                    };
                    _template.Questions.Add(region);
                    _editorCanvas.Children.Remove(_newRegionVisual);
                    var finalVisual = CreateRegionVisual(region);
                    _editorCanvas.Children.Add(finalVisual);
                    SelectRegion(region, finalVisual);
                    UpdateSummaryText();
                    SaveCurrentTemplate();
                }
                else
                {
                    _editorCanvas.Children.Remove(_newRegionVisual);
                }
                _newRegionVisual = null;
                if (_addAnswerAreaMode)
                {
                    _addAnswerAreaMode = false;
                    _answerAreaParent = null;
                    _editorCanvas.Cursor = Cursors.Arrow;
                    _questionSettingsButton.Content =
                        "题型/空格";
                }
                _addRegionMode = false;
                _addRegionButton.Content = "新增题框";
                SetProgress(
                    "题框编辑",
                    "新增题框已完成；可继续拖动微调。",
                    100);
                e.Handled = true;
            }
        }

        private void OnEditorMouseLeave(object sender, MouseEventArgs e)
        {
            if (_dragRegionVisual == null && !_drawingRegion)
                return;
            if (e.LeftButton == MouseButtonState.Pressed)
                return;
            OnEditorMouseUp(
                sender,
                new MouseButtonEventArgs(
                    Mouse.PrimaryDevice,
                    Environment.TickCount,
                    MouseButton.Left)
                {
                    RoutedEvent = Mouse.MouseUpEvent
                });
        }

        private void UpdateRegionFromVisual(
            QuestionRegion region,
            Border visual)
        {
            NormalizedRectangle next =
                new NormalizedRectangle(
                Canvas.GetLeft(visual) / _editorCanvas.Width,
                Canvas.GetTop(visual) / _editorCanvas.Height,
                visual.Width / _editorCanvas.Width,
                visual.Height / _editorCanvas.Height).Clamp();
            if (region != null && region.IsAnswerArea)
            {
                QuestionRegion parent =
                    FindParentQuestion(region);
                if (parent != null)
                {
                    next = IntersectBounds(
                        next,
                        parent.Bounds);
                }
            }
            region.Bounds = next;
        }

        private void CompleteNewAnswerArea(
            double width,
            double height)
        {
            if (_answerAreaParent == null)
            {
                _editorCanvas.Children.Remove(
                    _newRegionVisual);
                return;
            }
            NormalizedRectangle proposed =
                new NormalizedRectangle(
                    Canvas.GetLeft(_newRegionVisual) /
                        _editorCanvas.Width,
                    Canvas.GetTop(_newRegionVisual) /
                        _editorCanvas.Height,
                    width / _editorCanvas.Width,
                    height / _editorCanvas.Height)
                .Clamp();
            NormalizedRectangle bounds =
                IntersectBounds(
                    proposed,
                    _answerAreaParent.Bounds);
            if (bounds.IsEmpty)
            {
                _editorCanvas.Children.Remove(
                    _newRegionVisual);
                SetProgress(
                    "空格框未添加",
                    "空格框必须位于选中的题框内部。",
                    _progress.Value);
                return;
            }

            if (_answerAreaParent.AnswerAreas == null)
            {
                _answerAreaParent.AnswerAreas =
                    new List<QuestionRegion>();
            }
            int next =
                _answerAreaParent.AnswerAreas.Count + 1;
            var area = new QuestionRegion
            {
                Number =
                    _answerAreaParent.Number +
                    "-空" + next,
                DisplayName =
                    "第" +
                    _answerAreaParent.Number +
                    "题-空" + next,
                SortOrder = next,
                Bounds = bounds,
                Enabled = true,
                EvaluationMode =
                    QuestionEvaluationMode.WholeQuestion,
                ParentQuestionId =
                    _answerAreaParent.Id,
                IsAnswerArea = true,
                Notes = "教师手动添加的答案区域"
            };
            _answerAreaParent.AnswerAreas.Add(area);
            _answerAreaParent.EvaluationMode =
                QuestionEvaluationMode
                    .MultipleAnswerAreas;
            RenderTemplateEditor();
            SaveCurrentTemplate();
            SetProgress(
                "多空题设置完成",
                "已添加“空" + next +
                "”；识别时每个空单独判断，" +
                "任一空错误则整题错误。",
                100);
        }

        private QuestionRegion FindParentQuestion(
            QuestionRegion area)
        {
            if (_template == null ||
                _template.Questions == null ||
                area == null)
            {
                return null;
            }
            if (!area.IsAnswerArea)
            {
                return area;
            }
            return _template.Questions.FirstOrDefault(
                item =>
                    item != null &&
                    string.Equals(
                        item.Id,
                        area.ParentQuestionId,
                        StringComparison.OrdinalIgnoreCase));
        }

        private static NormalizedRectangle IntersectBounds(
            NormalizedRectangle left,
            NormalizedRectangle right)
        {
            NormalizedRectangle first = left.Clamp();
            NormalizedRectangle second = right.Clamp();
            double x = Math.Max(first.X, second.X);
            double y = Math.Max(first.Y, second.Y);
            double endX = Math.Min(
                first.Right,
                second.Right);
            double endY = Math.Min(
                first.Bottom,
                second.Bottom);
            return new NormalizedRectangle(
                x,
                y,
                Math.Max(0, endX - x),
                Math.Max(0, endY - y));
        }

        private Point ClampPoint(Point point)
        {
            return new Point(
                Math.Max(0, Math.Min(_editorCanvas.Width, point.X)),
                Math.Max(0, Math.Min(_editorCanvas.Height, point.Y)));
        }

        private async void DetectQuestionRegions()
        {
            if (_templateBitmap == null || _busy)
                return;
            SetBusy(true);
            SetProgress(
                "正在自动框题",
                "识别“一、”“1、”“（1）”等题号位置……",
                20);
            try
            {
                if (_template == null ||
                    string.IsNullOrWhiteSpace(
                        _template.ReferenceImagePath) ||
                    !System.IO.File.Exists(
                        _template.ReferenceImagePath))
                {
                    throw new InvalidOperationException(
                        "参考页文件不存在，请重新选择参考页。");
                }

                SetProgress(
                    "正在判断页面方向",
                    "先判断文字内容方向，再定位题号；方向不确定时不会生成猜测框。",
                    30);
                var orientation =
                    await ReferenceOrientationSelector.SelectAsync(
                        _template.ReferenceImagePath,
                        _store.ImportCacheDirectory,
                        System.Threading.CancellationToken.None,
                        true);
                if (!orientation.IsAccepted ||
                    orientation.Best == null)
                {
                    if (string.IsNullOrWhiteSpace(
                            _template.Notes) ||
                        _template.Notes.IndexOf(
                            OrientationVerifiedNote,
                            StringComparison.Ordinal) < 0)
                    {
                        _templateRequiresRepair = true;
                        _templateRequiresTeacherReview =
                            false;
                        RenderTemplateEditor();
                        UpdateCommandState();
                    }
                    SetProgress(
                        "自动框题已停止",
                        orientation.Message,
                        0);
                    MessageBox.Show(
                        this,
                        orientation.Message,
                        "自动框题",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                string detectionPath =
                    _template.ReferenceImagePath;
                Bitmap uprightBitmap = null;
                string uprightPath = null;
                var committedUpright = false;
                TemplateDefinition stagedTemplate = null;
                try
                {
                    stagedTemplate =
                        CloneDataContract(_template);
                    stagedTemplate.Id =
                        Guid.NewGuid().ToString("N");
                    stagedTemplate.Version =
                        Math.Max(1, _template.Version + 1);
                    stagedTemplate.CreatedUtc =
                        DateTime.UtcNow;
                    stagedTemplate.UpdatedUtc =
                        stagedTemplate.CreatedUtc;

                    if (orientation.AppliedRotationDegrees != 0)
                    {
                        uprightPath = System.IO.Path.Combine(
                            _store.TemplatesDirectory,
                            stagedTemplate.Id +
                                "-reference-upright-" +
                                Guid.NewGuid().ToString("N")
                                    .Substring(0, 8) +
                                ".png");
                        uprightBitmap =
                            await CreateAndSaveOrientedReferenceAsync(
                                _template.ReferenceImagePath,
                                orientation
                                    .AppliedRotationDegrees,
                                uprightPath);
                        detectionPath = uprightPath;
                    }

                    var regionBuild =
                        await BuildQuestionRegionsAsync(
                            detectionPath,
                            orientation.Best.AnchorDetection,
                            orientation.Best.LayoutDetection,
                            orientation
                                .UsedDeclaredUprightFallback);

                    if (uprightBitmap != null)
                    {
                        stagedTemplate.ReferenceImagePath =
                            uprightPath;
                        stagedTemplate.ReferencePixelWidth =
                            uprightBitmap.Width;
                        stagedTemplate.ReferencePixelHeight =
                            uprightBitmap.Height;
                    }
                    stagedTemplate.Questions =
                        regionBuild.Questions;
                    PopulateAnswerAreas(
                        uprightBitmap ?? _templateBitmap,
                        stagedTemplate.Questions);
                    stagedTemplate.Notes =
                        (regionBuild.RequiresTeacherReview
                            ? TeacherReviewNote
                            : OrientationVerifiedNote) +
                        " 自动框题：" +
                        orientation.Message + " " +
                        regionBuild.Message;
                    stagedTemplate.UpdatedUtc =
                        DateTime.UtcNow;

                    BatchProject stagedBatch = null;
                    if (_batch != null)
                    {
                        stagedBatch =
                            CloneDataContract(_batch);
                        ResetBatchRecognitionForReferenceChange(
                            stagedBatch);
                        stagedBatch.Template =
                            stagedTemplate;
                        stagedBatch.TemplateId =
                            stagedTemplate.Id;
                    }

                    try
                    {
                        await _store.SaveTemplateAsync(
                            stagedTemplate);
                        if (stagedBatch != null)
                        {
                            await _store.SaveBatchAsync(
                                stagedBatch);
                        }
                    }
                    catch
                    {
                        TryCleanupStagedTemplate(
                            stagedTemplate,
                            uprightPath);
                        throw;
                    }

                    _template = stagedTemplate;
                    _templateRequiresRepair = false;
                    _templateRequiresTeacherReview =
                        regionBuild.RequiresTeacherReview;
                    if (stagedBatch != null)
                    {
                        _batch = stagedBatch;
                        ClearStatistics();
                        RefreshStudentRows();
                    }
                    if (uprightBitmap != null)
                    {
                        ReplaceTemplateBitmap(
                            uprightBitmap);
                        uprightBitmap = null;
                    }
                    committedUpright = true;
                    RenderTemplateEditor();
                    SetProgress(
                        "自动框题完成",
                        string.Format(
                            "{0} 识别 {1} 个题号区域（{2}），置信度 {3:0}%。{4}",
                            orientation.Message,
                            _template.Questions.Count,
                            regionBuild.Mode,
                            regionBuild.Confidence * 100.0,
                            regionBuild.RequiresTeacherReview
                                ? " 请检查后点击“保存题框”才能开始识别。"
                                : string.Empty),
                        100);
                }
                finally
                {
                    if (uprightBitmap != null)
                        uprightBitmap.Dispose();
                    if (!committedUpright &&
                        !string.IsNullOrWhiteSpace(
                            uprightPath))
                    {
                        try
                        {
                            if (System.IO.File.Exists(
                                uprightPath))
                            {
                                System.IO.File.Delete(
                                    uprightPath);
                            }
                        }
                        catch
                        {
                            // A failed staging cleanup must not hide
                            // the actual recognition error.
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                ShowError("自动框题失败", exception);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void ShowQuestionSettingsMenu(
            FrameworkElement anchor)
        {
            if (_addAnswerAreaMode)
            {
                _addAnswerAreaMode = false;
                _answerAreaParent = null;
                _questionSettingsButton.Content =
                    "题型/空格";
                _editorCanvas.Cursor = Cursors.Arrow;
                RenderTemplateEditor();
                SetProgress(
                    "已取消新增空格",
                    "没有修改现有空格框。",
                    _progress.Value);
                return;
            }
            QuestionRegion parent =
                FindParentQuestion(_selectedRegion);
            if (parent == null)
            {
                MessageBox.Show(
                    this,
                    "请先单击一个题框，再设置“多空填空”或“整题判断”。",
                    "题型与空格",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var menu = new ContextMenu();
            menu.Items.Add(CreateQuestionMenuItem(
                "自动判断",
                delegate
                {
                    parent.EvaluationMode =
                        QuestionEvaluationMode.Auto;
                    RenderTemplateEditor();
                    SaveCurrentTemplate();
                    SetProgress(
                        "题型：自动判断",
                        "检测到两个及以上答案区时逐空识别，" +
                        "否则按普通整题识别。",
                        100);
                }));
            menu.Items.Add(CreateQuestionMenuItem(
                "多空填空（自动找空格）",
                delegate
                {
                    DetectAnswerAreasForQuestion(
                        parent);
                }));
            menu.Items.Add(CreateQuestionMenuItem(
                "手动新增一个空格框",
                delegate
                {
                    BeginAddAnswerArea(parent);
                }));
            menu.Items.Add(new Separator());
            menu.Items.Add(CreateQuestionMenuItem(
                "整题判断（画图/解决问题）",
                delegate
                {
                    parent.EvaluationMode =
                        QuestionEvaluationMode
                            .WholeQuestion;
                    RenderTemplateEditor();
                    SaveCurrentTemplate();
                    SetProgress(
                        "题型：整题判断",
                        "整个题框作为一道题；范围内任意错误标记都会判整题错误。",
                        100);
                }));
            menu.Items.Add(CreateQuestionMenuItem(
                "清除本题所有空格框",
                delegate
                {
                    parent.AnswerAreas =
                        new List<QuestionRegion>();
                    parent.EvaluationMode =
                        QuestionEvaluationMode.Auto;
                    RenderTemplateEditor();
                    SaveCurrentTemplate();
                    SetProgress(
                        "已清除空格框",
                        "本题已恢复为自动判断。",
                        100);
                }));
            if (anchor != null)
            {
                menu.PlacementTarget = anchor;
            }
            menu.IsOpen = true;
        }

        private static MenuItem CreateQuestionMenuItem(
            string header,
            RoutedEventHandler handler)
        {
            var item = new MenuItem
            {
                Header = header
            };
            item.Click += handler;
            return item;
        }

        private void DetectAnswerAreasForQuestion(
            QuestionRegion parent)
        {
            if (_templateBitmap == null ||
                parent == null)
            {
                return;
            }
            AnswerAreaDetectionResult detection =
                AnswerAreaDetector.Detect(
                    _templateBitmap,
                    parent);
            parent.AnswerAreas =
                detection.AnswerAreas ??
                new List<QuestionRegion>();
            parent.EvaluationMode =
                parent.AnswerAreas.Count >= 2
                    ? QuestionEvaluationMode
                        .MultipleAnswerAreas
                    : QuestionEvaluationMode.Auto;
            RenderTemplateEditor();
            SaveCurrentTemplate();
            SetProgress(
                "多空填空识别",
                detection.Message +
                (parent.AnswerAreas.Count == 0
                    ? " 请使用“手动新增一个空格框”。"
                    : " 绿色框可以继续拖动微调。"),
                parent.AnswerAreas.Count == 0
                    ? 0
                    : 100);
        }

        private void BeginAddAnswerArea(
            QuestionRegion parent)
        {
            if (parent == null)
            {
                return;
            }
            _addRegionMode = false;
            _addRegionButton.Content = "新增题框";
            _addAnswerAreaMode = true;
            _answerAreaParent = parent;
            _questionSettingsButton.Content =
                "取消新增空格";
            _editorCanvas.Cursor = Cursors.Cross;
            foreach (UIElement child in
                _editorCanvas.Children)
            {
                Border border = child as Border;
                if (border != null)
                {
                    border.IsHitTestVisible = false;
                }
            }
            SetProgress(
                "手动新增空格框",
                "请在选中题框内部拖出一个答案区域；" +
                "绿色框会按“空1、空2……”编号。",
                _progress.Value);
        }

        private void EnterAddRegionMode()
        {
            if (_template == null)
                return;
            if (_addAnswerAreaMode)
            {
                _addAnswerAreaMode = false;
                _answerAreaParent = null;
                _questionSettingsButton.Content =
                    "题型/空格";
                RenderTemplateEditor();
            }
            _addRegionMode = !_addRegionMode;
            _addRegionButton.Content = _addRegionMode
                ? "取消新增"
                : "新增题框";
            _editorCanvas.Cursor = _addRegionMode
                ? Cursors.Cross
                : Cursors.Arrow;
            SetProgress(
                "题框编辑",
                _addRegionMode
                    ? "在练习页面上按住鼠标拖出一道题的范围。"
                    : "已退出新增题框。",
                _progress.Value);
        }

        private void DeleteSelectedRegion()
        {
            if (_template == null || _selectedRegion == null)
            {
                MessageBox.Show(
                    this,
                    "请先单击一个题框。",
                    "删除题框",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }
            if (_selectedRegion.IsAnswerArea)
            {
                QuestionRegion parent =
                    FindParentQuestion(
                        _selectedRegion);
                if (parent != null &&
                    parent.AnswerAreas != null)
                {
                    parent.AnswerAreas.Remove(
                        _selectedRegion);
                    List<QuestionRegion> areas =
                        parent.AnswerAreas
                            .Where(item =>
                                item != null)
                            .OrderBy(item =>
                                item.SortOrder)
                            .ToList();
                    for (int index = 0;
                         index < areas.Count;
                         index++)
                    {
                        areas[index].SortOrder =
                            index + 1;
                        areas[index].Number =
                            parent.Number +
                            "-空" + (index + 1);
                        areas[index].DisplayName =
                            "第" + parent.Number +
                            "题-空" + (index + 1);
                    }
                    parent.AnswerAreas = areas;
                    RenderTemplateEditor();
                    SaveCurrentTemplate();
                    SetProgress(
                        "已删除空格框",
                        "剩余答案区域已重新编号。",
                        100);
                }
                return;
            }
            _template.Questions.Remove(_selectedRegion);
            var ordered = _template.Questions
                .OrderBy(item => item.SortOrder)
                .ToList();
            for (var index = 0; index < ordered.Count; index++)
            {
                ordered[index].SortOrder = index + 1;
            }
            _template.Questions = ordered;
            RenderTemplateEditor();
            SaveCurrentTemplate();
        }

        private static BitmapSource BitmapToSource(Bitmap bitmap)
        {
            using (var stream = new System.IO.MemoryStream())
            {
                bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                stream.Position = 0;
                var source = new BitmapImage();
                source.BeginInit();
                source.CacheOption = BitmapCacheOption.OnLoad;
                source.StreamSource = stream;
                source.EndInit();
                source.Freeze();
                return source;
            }
        }
    }
}
