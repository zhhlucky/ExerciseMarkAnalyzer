using ExerciseMarkAnalyzer.Core;
using ExerciseMarkAnalyzer.UI;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Forms = System.Windows.Forms;

namespace ExerciseMarkAnalyzer
{
    public sealed partial class MainWindow
    {
        private const string OrientationVerifiedNote =
            "[方向校验v1]";
        private const string TeacherReviewNote =
            "[待教师确认]";

        private readonly LocalStore _store = new LocalStore();
        private readonly ObservableCollection<StudentListRow> _studentRows =
            new ObservableCollection<StudentListRow>();
        private readonly ObservableCollection<QuestionSummaryRow> _questionRows =
            new ObservableCollection<QuestionSummaryRow>();
        private readonly ObservableCollection<StudentSummaryRow> _studentSummaryRows =
            new ObservableCollection<StudentSummaryRow>();
        private readonly ObservableCollection<TopQuestionRow> _topRows =
            new ObservableCollection<TopQuestionRow>();
        private readonly ObservableCollection<AnomalyRow> _anomalyRows =
            new ObservableCollection<AnomalyRow>();

        private TemplateDefinition _template;
        private BatchProject _batch;
        private Bitmap _templateBitmap;
        private CancellationTokenSource _analysisCancellation;
        private bool _busy;
        private bool _clearingLocalData;
        private bool _templateRequiresRepair;
        private bool _templateRequiresTeacherReview;

        private void InitializeLogic()
        {
            InitializeEditor();
            _studentGrid.ItemsSource = _studentRows;
            _questionGrid.ItemsSource = _questionRows;
            _studentStatsGrid.ItemsSource = _studentSummaryRows;
            _topGrid.ItemsSource = _topRows;
            _anomalyGrid.ItemsSource = _anomalyRows;
            _studentGrid.CellEditEnding += OnStudentCellEditEnding;
            Loaded += OnWindowLoaded;
            Closing += OnWindowClosing;
            UpdateCommandState();
        }

        partial void OnCreateTemplate(object sender, RoutedEventArgs e)
        {
            BeginCreateTemplate();
        }

        partial void OnImportFiles(object sender, RoutedEventArgs e)
        {
            BeginImportFiles();
        }

        partial void OnImportFolder(object sender, RoutedEventArgs e)
        {
            BeginImportFolder();
        }

        partial void OnAutoDetectQuestions(object sender, RoutedEventArgs e)
        {
            DetectQuestionRegions();
        }

        partial void OnReplaceReferencePage(object sender, RoutedEventArgs e)
        {
            BeginReplaceReferencePage();
        }

        partial void OnAddQuestionRegion(object sender, RoutedEventArgs e)
        {
            EnterAddRegionMode();
        }

        partial void OnDeleteQuestionRegion(object sender, RoutedEventArgs e)
        {
            DeleteSelectedRegion();
        }

        partial void OnQuestionSettings(object sender, RoutedEventArgs e)
        {
            ShowQuestionSettingsMenu(
                sender as FrameworkElement);
        }

        partial void OnSaveTemplate(object sender, RoutedEventArgs e)
        {
            SaveCurrentTemplate();
        }

        partial void OnStartAnalysis(object sender, RoutedEventArgs e)
        {
            BeginAnalysis();
        }

        partial void OnCancelAnalysis(object sender, RoutedEventArgs e)
        {
            CancelAnalysis();
        }

        partial void OnExport(object sender, RoutedEventArgs e)
        {
            ExportStatistics();
        }

        partial void OnClearLocalData(object sender, RoutedEventArgs e)
        {
            BeginClearLocalData();
        }

        partial void OnFilesDropped(object sender, DragEventArgs e)
        {
            ImportDroppedItems(e);
        }

        partial void OnQuestionSelected(object sender, SelectionChangedEventArgs e)
        {
            DisplaySelectedQuestion();
        }

        private async void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var templates = await _store.GetTemplatesAsync();
                var batches = await _store.GetBatchesAsync();
                TemplateDefinition restoredTemplate = null;
                BatchProject restoredBatch = null;
                foreach (var candidate in batches
                    .Where(item => item != null &&
                        item.StudentPages != null &&
                        item.StudentPages.Count > 0)
                    .OrderByDescending(item => item.UpdatedUtc))
                {
                    var matching = templates.FirstOrDefault(item =>
                        item != null &&
                        string.Equals(
                            item.Id,
                            candidate.TemplateId,
                            StringComparison.OrdinalIgnoreCase));
                    if (matching == null)
                        matching = candidate.Template;
                    if (matching == null ||
                        string.IsNullOrWhiteSpace(matching.ReferenceImagePath) ||
                        !File.Exists(matching.ReferenceImagePath))
                    {
                        continue;
                    }
                    restoredBatch = candidate;
                    restoredTemplate = matching;
                    break;
                }

                if (restoredBatch == null || restoredTemplate == null)
                    return;

                _batch = restoredBatch;
                _template = restoredTemplate;
                _batch.Template = _template;
                _batch.TemplateId = _template.Id;
                ReplaceTemplateBitmap(
                    LoadBitmapUnlocked(_template.ReferenceImagePath));
                _templateRequiresRepair =
                    TemplateNeedsOrientationRepair(
                        _template,
                        _templateBitmap);
                _templateRequiresTeacherReview =
                    !_templateRequiresRepair &&
                    !string.IsNullOrWhiteSpace(
                        _template.Notes) &&
                    _template.Notes.IndexOf(
                        TeacherReviewNote,
                        StringComparison.Ordinal) >= 0;
                RenderTemplateEditor();
                RefreshStudentRows();
                var includedPages = _batch.StudentPages
                    .Where(page => page != null && !page.IsExcluded)
                    .ToList();
                if (!_templateRequiresRepair &&
                    !_templateRequiresTeacherReview &&
                    _batch.Statistics != null)
                {
                    RefreshStatistics();
                }
                else if (!_templateRequiresRepair &&
                    !_templateRequiresTeacherReview &&
                    includedPages.Count > 0 &&
                    includedPages.All(page =>
                        page.Status == PageProcessingStatus.Completed))
                {
                    _batch.Statistics = StatisticsService.Calculate(_batch);
                    RefreshStatistics();
                }
                else if (_templateRequiresRepair ||
                    _templateRequiresTeacherReview)
                {
                    ClearStatistics();
                }
                UpdateSummaryText();
                UpdateCommandState();
                if (_templateRequiresRepair)
                {
                    SetProgress(
                        "发现旧版异常题框",
                        "已暂停识别，正在重新判断页面方向并自动框题……",
                        0);
                    DetectQuestionRegions();
                }
                else if (_templateRequiresTeacherReview)
                {
                    SetProgress(
                        "候选题框待确认",
                        "请检查题框，确认无误后点击“保存题框”才能开始识别。",
                        0);
                }
                else
                {
                    SetProgress(
                        "已恢复上次批次",
                        _batch.Name + " · " +
                            _template.Questions.Count + " 道题",
                        _batch != null &&
                            _batch.Statistics != null
                                ? 100
                                : 0);
                }
            }
            catch (Exception exception)
            {
                SetProgress(
                    "未能恢复上次工作",
                    exception.Message,
                    0);
            }
        }

        private void OnWindowClosing(
            object sender,
            System.ComponentModel.CancelEventArgs e)
        {
            if (_clearingLocalData)
            {
                e.Cancel = true;
                return;
            }
            if (_analysisCancellation != null)
                _analysisCancellation.Cancel();
            try
            {
                if (_template != null)
                    _store.SaveTemplate(_template);
                if (_batch != null)
                    _store.SaveBatch(_batch);
            }
            catch
            {
                // Closing must not be blocked by a cache write failure.
            }
            if (_templateBitmap != null)
            {
                _templateBitmap.Dispose();
                _templateBitmap = null;
            }
        }

        private async void BeginCreateTemplate()
        {
            if (_busy)
                return;
            var dialog = new OpenFileDialog
            {
                Title = "新建批次：选择全班已批改练习",
                Filter = DocumentImporter.FileDialogFilter,
                Multiselect = true,
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) != true)
                return;

            await ImportPathsAsync(dialog.FileNames, true);
        }

        private async void BeginReplaceReferencePage()
        {
            if (_busy ||
                _template == null ||
                _templateBitmap == null ||
                _batch == null)
                return;
            var dialog = new OpenFileDialog
            {
                Title = "选择新的参考页（不会作为学生页重复导入）",
                Filter = DocumentImporter.FileDialogFilter,
                Multiselect = false,
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) != true)
                return;

            await ReplaceReferenceFromPathAsync(dialog.FileName);
        }

        private async Task ReplaceReferenceFromPathAsync(string path)
        {
            SetBusy(true);
            SetProgress(
                "正在更换参考页",
                "正在读取所选页面……",
                5);
            ReferenceBuildResult built = null;
            try
            {
                var importRoot = Path.Combine(
                    _store.ImportCacheDirectory,
                    "Reference-" + Guid.NewGuid().ToString("N"));
                var progress = new Progress<ImportProgress>(
                    value => SetProgress(
                        "正在更换参考页",
                        value.Message,
                        Math.Min(45, 5 + value.Percent * 0.4)));
                var pages = await DocumentImporter.ImportAsync(
                    new[] { path },
                    importRoot,
                    progress,
                    CancellationToken.None);
                if (pages.Count == 0)
                    throw new InvalidOperationException("没有读取到可用页面。");

                built = await BuildReferenceAsync(
                    pages[0].ImagePath,
                    _batch.Name);
                var stagedBatch =
                    CloneDataContract(_batch);
                stagedBatch.Template = built.Template;
                stagedBatch.TemplateId = built.Template.Id;
                ResetBatchRecognitionForReferenceChange(
                    stagedBatch);
                try
                {
                    await _store.SaveTemplateAsync(
                        built.Template);
                    await _store.SaveBatchAsync(stagedBatch);
                }
                catch
                {
                    TryCleanupStagedTemplate(
                        built.Template,
                        built.Template.ReferenceImagePath);
                    throw;
                }

                _template = built.Template;
                _batch = stagedBatch;
                _templateRequiresRepair = false;
                _templateRequiresTeacherReview =
                    built.RequiresTeacherReview;
                ReplaceTemplateBitmap(built.Bitmap);
                built.Bitmap = null;
                ClearStatistics();
                RefreshStudentRows();
                RenderTemplateEditor();
                UpdateCommandState();
                SetProgress(
                    "参考页已更换",
                    string.Format(
                        "自动识别 {0} 个题号区域（{1}，置信度 {2:0}%）；{3}",
                        _template.Questions.Count,
                        built.DetectionMode,
                        built.DetectionConfidence * 100.0,
                        built.RequiresTeacherReview
                            ? "请检查并点击“保存题框”后再识别。"
                            : "请确认或微调题框后重新识别。"),
                    100);

            }
            catch (Exception exception)
            {
                ShowError("更换参考页失败", exception);
                SetProgress("更换参考页失败", exception.Message, 0);
            }
            finally
            {
                if (built != null && built.Bitmap != null)
                    built.Bitmap.Dispose();
                SetBusy(false);
            }
        }

        private async Task<ReferenceBuildResult> BuildReferenceAsync(
            string imagePath,
            string batchName)
        {
            SetProgress(
                "正在判断页面方向",
                "正在比较卷头朝上的 0°、90°、180°、270°方向……",
                48);
            var orientation =
                await ReferenceOrientationSelector.SelectAsync(
                    imagePath,
                    _store.ImportCacheDirectory,
                    CancellationToken.None,
                    true);
            if (!orientation.IsAccepted ||
                orientation.Best == null)
            {
                throw new InvalidOperationException(
                    orientation.Message);
            }

            var next = new TemplateDefinition
            {
                Name = batchName + " · 自动参考页",
                Notes =
                    "由已批改练习自动生成参考页和题区。" +
                    orientation.Message
            };
            var referencePath = Path.Combine(
                _store.TemplatesDirectory,
                next.Id + "-reference-v" +
                    next.Version.ToString() + "-" +
                    Guid.NewGuid().ToString("N").Substring(0, 8) +
                    ".png");
            Bitmap upright = null;
            var keepReference = false;
            try
            {
                upright =
                    await CreateAndSaveOrientedReferenceAsync(
                        imagePath,
                        orientation.AppliedRotationDegrees,
                        referencePath);
                next.ReferencePixelWidth = upright.Width;
                next.ReferencePixelHeight = upright.Height;
                next.ReferenceImagePath = referencePath;

                SetProgress(
                    "正在自动识别题号",
                    orientation.Message +
                        " 正在定位“一、”“1、”“（1）”等题号并划分题区……",
                    60);
                var regionBuild =
                    await BuildQuestionRegionsAsync(
                        referencePath,
                        orientation.Best.AnchorDetection,
                        orientation.Best.LayoutDetection,
                        orientation
                            .UsedDeclaredUprightFallback);
                next.Questions = regionBuild.Questions;
                PopulateAnswerAreas(
                    upright,
                    next.Questions);
                next.Notes =
                    (regionBuild.RequiresTeacherReview
                        ? TeacherReviewNote
                        : OrientationVerifiedNote) +
                    " 由已批改练习自动生成参考页和题区。" +
                    orientation.Message + " " +
                    regionBuild.Message;
                next.UpdatedUtc = DateTime.UtcNow;
                var result = new ReferenceBuildResult
                {
                    Template = next,
                    Bitmap = upright,
                    DetectionCount = next.Questions.Count,
                    DetectionConfidence = regionBuild.Confidence,
                    DetectionMode =
                        regionBuild.Mode +
                        (orientation.AppliedRotationDegrees == 0
                            ? string.Empty
                            : " · 自动转正"),
                    DetectionMessage =
                        orientation.Message + " " +
                        regionBuild.Message,
                    RequiresTeacherReview =
                        regionBuild.RequiresTeacherReview
                };
                upright = null;
                keepReference = true;
                return result;
            }
            finally
            {
                if (upright != null)
                    upright.Dispose();
                if (!keepReference)
                {
                    try
                    {
                        if (File.Exists(referencePath))
                            File.Delete(referencePath);
                    }
                    catch
                    {
                        // Failed-build cleanup must not hide the
                        // actual orientation or question error.
                    }
                }
            }
        }

        private async Task<QuestionRegionBuildResult>
            BuildQuestionRegionsAsync(
                string referencePath,
                QuestionAnchorDetectionResult anchorDetection,
                QuestionDetectionResult layoutDetection,
                bool allowDeclaredLayoutFallback)
        {
            double twoColumnSplit;
            var hasBalancedTwoColumnLayout =
                TryGetBalancedTwoColumnSplit(
                    layoutDetection,
                    out twoColumnSplit);
            TwoColumnQuestionAnchorDetectionResult
                twoColumnDetection = null;
            string twoColumnFailure = null;
            if (hasBalancedTwoColumnLayout)
            {
                try
                {
                    twoColumnDetection =
                        await TwoColumnQuestionAnchorDetector.DetectAsync(
                            referencePath,
                            twoColumnSplit,
                            _store.TemplatesDirectory,
                            CancellationToken.None);
                }
                catch (Exception exception)
                {
                    twoColumnFailure = exception.Message;
                }
            }

            var useTwoColumnAnchors =
                twoColumnDetection != null &&
                twoColumnDetection.HasBothColumns &&
                twoColumnDetection.Anchors != null &&
                twoColumnDetection.Anchors.Count > 0;
            var useTwoColumnLayoutFallback =
                hasBalancedTwoColumnLayout &&
                !useTwoColumnAnchors;
            var useLeadingLayoutCompletion =
                !hasBalancedTwoColumnLayout &&
                QuestionRegionPlanner
                    .ShouldCompleteMissingLeadingQuestion(
                    anchorDetection,
                    layoutDetection);
            var hasAnchors =
                anchorDetection != null &&
                anchorDetection.Anchors != null &&
                anchorDetection.Anchors.Count > 0;

            var result = new QuestionRegionBuildResult();
            if (useTwoColumnAnchors)
            {
                result.Questions = CreateQuestionRegions(
                    twoColumnDetection.Anchors);
                result.Confidence =
                    twoColumnDetection.Anchors.Average(
                        item => item.Confidence);
                result.Mode = "A3/双栏题号识别";
                result.Message = twoColumnDetection.Message;
            }
            else if (useLeadingLayoutCompletion)
            {
                result.Questions = CreateQuestionRegions(
                    layoutDetection.Regions);
                result.Confidence = Math.Min(
                    0.90,
                    0.55 * layoutDetection.Confidence +
                    0.45 * anchorDetection.Anchors.Average(
                        item => item.Confidence));
                result.Mode = "题号识别+版面补全";
                result.Message =
                    "题号序列从第2题开始，已用稳定版面分区补回第1题。";
            }
            else if (hasAnchors &&
                !useTwoColumnLayoutFallback)
            {
                result.Questions = CreateQuestionRegions(
                    anchorDetection.Anchors);
                result.Confidence =
                    anchorDetection.Anchors.Average(
                        item => item.Confidence);
                result.Mode = anchorDetection.OcrAvailable
                    ? "离线题号识别"
                    : "彩色题号与版面回退";
                result.Message = anchorDetection.Message;
            }
            else if (useTwoColumnLayoutFallback &&
                layoutDetection != null &&
                layoutDetection.Regions != null &&
                layoutDetection.Regions.Count >= 4)
            {
                result.Questions = CreateQuestionRegions(
                    layoutDetection.Regions);
                result.Confidence =
                    layoutDetection.Confidence * 0.72;
                result.Mode = "A3/双栏版面回退（请检查）";
                result.RequiresTeacherReview = true;
                result.Message =
                    "识别到左右双栏，但题号识别不完整；" +
                    "已生成双栏候选题区，请在开始识别前检查。" +
                    (string.IsNullOrWhiteSpace(twoColumnFailure)
                        ? string.Empty
                        : " " + twoColumnFailure);
            }
            else if (allowDeclaredLayoutFallback &&
                layoutDetection != null &&
                layoutDetection.Regions != null &&
                layoutDetection.Regions.Count >= 2 &&
                layoutDetection.Confidence >= 0.62)
            {
                result.Questions = CreateQuestionRegions(
                    layoutDetection.Regions);
                result.Confidence =
                    layoutDetection.Confidence * 0.68;
                result.Mode =
                    "竖版规则+版面候选（请检查）";
                result.RequiresTeacherReview = true;
                result.Message =
                    "当前电脑未提供可靠的离线文字方向证据；" +
                    "已按卷头朝上的拍摄规则生成候选题框，请先检查。";
            }

            if (result.Questions == null ||
                result.Questions.Count == 0)
            {
                throw new InvalidOperationException(
                    "没有找到足够可靠的题号区域。" +
                    "请把练习竖版、卷头朝上并清晰重拍，" +
                    "或使用“新增题框”手动框选；软件不会生成猜测题框。");
            }
            return result;
        }

        private static bool TemplateNeedsOrientationRepair(
            TemplateDefinition template,
            Bitmap referenceBitmap)
        {
            if (template == null || referenceBitmap == null)
                return false;
            if (referenceBitmap.Width >
                referenceBitmap.Height)
            {
                return true;
            }
            if (!string.IsNullOrWhiteSpace(template.Notes) &&
                template.Notes.IndexOf(
                    OrientationVerifiedNote,
                    StringComparison.Ordinal) >= 0)
            {
                return false;
            }
            if (template.Questions == null ||
                template.Questions.Count == 0)
            {
                return true;
            }
            return template.Questions.Any(item =>
                item != null &&
                item.Bounds.Width * item.Bounds.Height >= 0.52);
        }

        private static bool TryGetBalancedTwoColumnSplit(
            QuestionDetectionResult detection,
            out double split)
        {
            split = 0.5;
            if (detection == null ||
                detection.ColumnCount != 2 ||
                detection.Regions == null ||
                detection.Regions.Count < 4)
            {
                return false;
            }

            var left = detection.Regions
                .Where(item => item.X + item.Width * 0.5 < 0.5)
                .ToList();
            var right = detection.Regions
                .Where(item => item.X + item.Width * 0.5 >= 0.5)
                .ToList();
            if (left.Count < 2 || right.Count < 2)
            {
                return false;
            }

            var leftStart = left.Min(item => item.X);
            var leftEnd = left.Max(item => item.X + item.Width);
            var rightStart = right.Min(item => item.X);
            var rightEnd = right.Max(item => item.X + item.Width);
            var leftWidth = Math.Max(0, leftEnd - leftStart);
            var rightWidth = Math.Max(0, rightEnd - rightStart);
            var balance = Math.Min(leftWidth, rightWidth) /
                Math.Max(0.001, Math.Max(leftWidth, rightWidth));
            var gutter = rightStart - leftEnd;
            var accepted = balance >= 0.72 &&
                gutter >= 0.012 &&
                leftEnd <= 0.60 &&
                rightStart >= 0.40;
            if (accepted)
            {
                split = Math.Max(
                    0.30,
                    Math.Min(0.70, (leftEnd + rightStart) * 0.5));
            }
            return accepted;
        }

        private static void ResetBatchRecognitionForReferenceChange(
            BatchProject batch)
        {
            batch.Statistics = null;
            if (batch.Anomalies != null)
                batch.Anomalies.Clear();
            if (batch.ManualCorrections != null)
                batch.ManualCorrections.Clear();
            foreach (var page in batch.StudentPages)
            {
                page.Status = PageProcessingStatus.Pending;
                page.Alignment = null;
                page.FailureMessage = null;
                if (page.QuestionResults != null)
                    page.QuestionResults.Clear();
                if (page.Anomalies != null)
                    page.Anomalies.Clear();
            }
        }

        private sealed class ReferenceBuildResult
        {
            public TemplateDefinition Template;
            public Bitmap Bitmap;
            public int DetectionCount;
            public double DetectionConfidence;
            public string DetectionMode;
            public string DetectionMessage;
            public bool RequiresTeacherReview;
        }

        private sealed class QuestionRegionBuildResult
        {
            public QuestionRegionBuildResult()
            {
                Questions = new List<QuestionRegion>();
                Mode = string.Empty;
                Message = string.Empty;
            }

            public List<QuestionRegion> Questions;
            public double Confidence;
            public string Mode;
            public string Message;
            public bool RequiresTeacherReview;
        }

        private static List<QuestionRegion> CreateQuestionRegions(
            IList<QuestionAnchor> anchors)
        {
            var result = new List<QuestionRegion>();
            if (anchors == null)
                return result;
            for (var index = 0; index < anchors.Count; index++)
            {
                var anchor = anchors[index];
                if (anchor == null)
                    continue;
                var label = string.IsNullOrWhiteSpace(anchor.Label)
                    ? (index + 1).ToString()
                    : anchor.Label;
                result.Add(new QuestionRegion
                {
                    Number = label,
                    DisplayName =
                        anchor.Level == QuestionAnchorLevel.Primary
                            ? "第" + label + "题"
                            : label,
                    SortOrder = result.Count + 1,
                    Bounds = anchor.Bounds.Clamp(),
                    Enabled = true,
                    Notes = string.Format(
                        "自动题号定位；来源={0}；置信度={1:0}%",
                        anchor.Source,
                        anchor.Confidence * 100.0)
                });
            }
            return result;
        }

        private static List<QuestionRegion> CreateQuestionRegions(
            IList<NormalizedRectangle> regions)
        {
            var result = new List<QuestionRegion>();
            if (regions == null)
                return result;
            for (var index = 0; index < regions.Count; index++)
            {
                result.Add(new QuestionRegion
                {
                    Number = (index + 1).ToString(),
                    DisplayName = "第" + (index + 1) + "题",
                    SortOrder = index + 1,
                    Bounds = regions[index].Clamp(),
                    Enabled = true
                });
            }
            return result;
        }

        private static void PopulateAnswerAreas(
            Bitmap reference,
            IEnumerable<QuestionRegion> questions)
        {
            if (reference == null || questions == null)
            {
                return;
            }
            foreach (QuestionRegion question in questions)
            {
                if (question == null ||
                    !question.Enabled ||
                    question.IsAnswerArea)
                {
                    continue;
                }
                AnswerAreaDetectionResult detection =
                    AnswerAreaDetector.Detect(
                        reference,
                        question);
                question.AnswerAreas =
                    detection.AnswerAreas ??
                    new List<QuestionRegion>();
                question.EvaluationMode =
                    question.AnswerAreas.Count >= 2
                        ? QuestionEvaluationMode
                            .MultipleAnswerAreas
                        : QuestionEvaluationMode.Auto;
                question.Notes =
                    (question.Notes ?? String.Empty) +
                    " " + detection.Message;
            }
        }

        private async void BeginImportFiles()
        {
            if (_busy || !EnsureCurrentBatchForAppend())
                return;
            var dialog = new OpenFileDialog
            {
                Title = "追加到当前批次",
                Filter = DocumentImporter.FileDialogFilter,
                Multiselect = true,
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) != true)
                return;
            await ImportPathsAsync(dialog.FileNames, false);
        }

        private async void BeginImportFolder()
        {
            if (_busy)
                return;
            using (var dialog = new Forms.FolderBrowserDialog())
            {
                dialog.Description =
                    "选择包含全班已批改练习的文件夹（将新建批次）";
                dialog.ShowNewFolderButton = false;
                if (dialog.ShowDialog() != Forms.DialogResult.OK)
                    return;
                await ImportPathsAsync(new[] { dialog.SelectedPath }, true);
            }
        }

        private async void ImportDroppedItems(DragEventArgs e)
        {
            if (_busy || !e.Data.GetDataPresent(DataFormats.FileDrop))
                return;
            var items = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (items == null || items.Length == 0)
                return;

            var createNewBatch = !HasActiveBatch();
            if (!createNewBatch)
            {
                var choice = MessageBox.Show(
                    this,
                    "当前已打开“" + _batch.Name + "”。\n\n" +
                    "选择“是”：追加到当前批次\n" +
                    "选择“否”：用拖入内容新建免模板批次\n" +
                    "选择“取消”：不导入",
                    "拖入练习",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);
                if (choice == MessageBoxResult.Cancel)
                    return;
                createNewBatch = choice == MessageBoxResult.No;
            }
            await ImportPathsAsync(items, createNewBatch);
        }

        private async Task ImportPathsAsync(
            IEnumerable<string> paths,
            bool createNewBatch)
        {
            var pathList = paths == null
                ? new string[0]
                : paths
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .ToArray();
            if (pathList.Length == 0)
                return;
            if (!createNewBatch && !EnsureCurrentBatchForAppend())
                return;

            var targetBatch = createNewBatch
                ? new BatchProject
                {
                    Name = "练习批次-" +
                        DateTime.Now.ToString("yyyyMMdd-HHmmss")
                }
                : _batch;
            var available = DocumentImporter.MaximumPages -
                targetBatch.StudentPages.Count;
            if (available <= 0)
            {
                MessageBox.Show(
                    this,
                    "当前批次已达到 150 张上限。",
                    "导入练习",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            SetBusy(true);
            ReferenceBuildResult built = null;
            try
            {
                var cache = _store.GetBatchImportCacheDirectory(targetBatch.Id);
                var progress = new Progress<ImportProgress>(
                    value => SetProgress(
                        createNewBatch
                            ? "正在新建免模板批次"
                            : "正在追加练习",
                        value.Message +
                            (value.Total > 0
                                ? "  " + value.Current + " / " + value.Total
                                : string.Empty),
                        value.Percent));
                var imported = await DocumentImporter.ImportAsync(
                    pathList,
                    cache,
                    progress,
                    CancellationToken.None);
                imported = await FilterImportedPagesByQualityAsync(imported);
                if (imported.Count == 0)
                {
                    throw new InvalidOperationException(
                        "没有符合要求的竖版清晰页面。请按提示重新拍照后导入。");
                }

                var existing = new HashSet<string>(
                    targetBatch.StudentPages.Select(
                        page => BuildPageKey(page.SourcePath, page.SourcePageNumber)),
                    StringComparer.OrdinalIgnoreCase);
                var added = 0;
                foreach (var page in imported)
                {
                    if (targetBatch.StudentPages.Count >=
                        DocumentImporter.MaximumPages)
                        break;
                    var key = BuildPageKey(page.SourcePath, page.SourcePageNumber);
                    if (existing.Contains(key))
                        continue;
                    existing.Add(key);
                    targetBatch.StudentPages.Add(new StudentPage
                    {
                        Id = page.Id,
                        StudentName = page.StudentName,
                        StudentNumber =
                            (targetBatch.StudentPages.Count + 1).ToString(),
                        SourcePath = page.SourcePath,
                        ImagePath = page.ImagePath,
                        SourcePageNumber = page.SourcePageNumber,
                        Status = PageProcessingStatus.Pending
                    });
                    added++;
                }

                if (createNewBatch)
                {
                    if (targetBatch.StudentPages.Count == 0)
                    {
                        throw new InvalidOperationException(
                            "没有读取到可用的学生练习页面。");
                    }

                    SetProgress(
                        "正在建立参考页",
                        "保留首张学生练习，并用它自动生成参考页和题区……",
                        50);
                    built = await BuildReferenceAsync(
                        targetBatch.StudentPages[0].ImagePath,
                        targetBatch.Name);
                    targetBatch.Template = built.Template;
                    targetBatch.TemplateId = built.Template.Id;
                    targetBatch.Statistics = null;
                    try
                    {
                        await _store.SaveTemplateAsync(
                            built.Template);
                        await _store.SaveBatchAsync(targetBatch);
                    }
                    catch
                    {
                        TryCleanupStagedTemplate(
                            built.Template,
                            built.Template.ReferenceImagePath);
                        throw;
                    }

                    _template = built.Template;
                    _batch = targetBatch;
                    _templateRequiresRepair = false;
                    _templateRequiresTeacherReview =
                        built.RequiresTeacherReview;
                    ReplaceTemplateBitmap(built.Bitmap);
                    built.Bitmap = null;
                    ClearStatistics();
                    RefreshStudentRows();
                    RenderTemplateEditor();
                    UpdateCommandState();
                    SetProgress(
                        "免模板批次已建立",
                        string.Format(
                            "已导入 {0} 张；首张仍计入学生页，自动识别 {1} 个题号区域（{2}，置信度 {3:0}%）。{4}",
                            _batch.StudentPages.Count,
                            _template.Questions.Count,
                            built.DetectionMode,
                            built.DetectionConfidence * 100.0,
                            built.RequiresTeacherReview
                                ? " 请检查并点击“保存题框”后再开始识别。"
                                : string.Empty),
                        100);
                    return;
                }

                targetBatch.Template = _template;
                targetBatch.TemplateId = _template.Id;
                targetBatch.Statistics = null;
                await _store.SaveBatchAsync(targetBatch);
                RefreshStudentRows();
                ClearStatistics();
                UpdateSummaryText();
                SetProgress(
                    "追加完成",
                    string.Format(
                        "新增 {0} 张，当前共 {1} / 150 张。",
                        added,
                        targetBatch.StudentPages.Count),
                    100);
            }
            catch (ImportLimitExceededException exception)
            {
                ShowError("导入数量超过上限", exception);
            }
            catch (Exception exception)
            {
                ShowError("导入失败", exception);
                SetProgress("导入失败", exception.Message, 0);
            }
            finally
            {
                if (built != null && built.Bitmap != null)
                    built.Bitmap.Dispose();
                SetBusy(false);
            }
        }

        private async Task<List<ImportedPage>>
            FilterImportedPagesByQualityAsync(
                IList<ImportedPage> imported)
        {
            if (imported == null || imported.Count == 0)
            {
                return new List<ImportedPage>();
            }

            SetProgress(
                "正在检查拍摄质量",
                "只接收清晰的竖版整页照片；轻微歪斜会在识别时自动校正……",
                18);
            var checks = await Task.Run(
                () => imported
                    .AsParallel()
                    .AsOrdered()
                    .WithDegreeOfParallelism(
                        Math.Min(4, Math.Max(1, imported.Count)))
                    .Select(page => new ImportedPageQualityCheck
                    {
                        Page = page,
                        Inspection = PageQualityInspector.Inspect(page)
                    })
                    .ToList());

            var rejected = checks
                .Where(item => !item.Inspection.IsAccepted)
                .ToList();
            var accepted = checks
                .Where(item => item.Inspection.IsAccepted)
                .ToList();
            if (rejected.Count > 0)
            {
                MessageBox.Show(
                    this,
                    "已跳过 " + rejected.Count +
                        " 张不符合拍摄规范的页面：\n\n" +
                    FormatQualityItems(
                        rejected,
                        item => item.Inspection.BlockingReason) +
                    "\n\n请竖着拍完整页面，保持文字和红笔痕迹清晰。" +
                    "轻微歪斜可以由软件自动校正。",
                    "横版或模糊页面已跳过",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            var lowerResolution = accepted
                .Where(item =>
                    !item.Inspection.MeetsRecommendedResolution)
                .ToList();
            if (lowerResolution.Count > 0)
            {
                var choice = MessageBox.Show(
                    this,
                    lowerResolution.Count +
                        " 张页面清晰但分辨率偏低：\n\n" +
                    FormatQualityItems(
                        lowerResolution,
                        item => item.Inspection.Warning) +
                    "\n\n普通练习可以尝试继续；A3或题目密集的考卷" +
                    "建议竖版整页拍摄，至少 " +
                    PageQualityInspector.RecommendedPortraitWidth + "×" +
                    PageQualityInspector.RecommendedPortraitHeight +
                    " 像素。\n是否仍然导入？",
                    "分辨率偏低",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);
                if (choice != MessageBoxResult.Yes)
                {
                    return new List<ImportedPage>();
                }
            }
            return accepted.Select(item => item.Page).ToList();
        }

        private static string FormatQualityItems(
            IList<ImportedPageQualityCheck> items,
            Func<ImportedPageQualityCheck, string> reasonSelector)
        {
            const int maximumDisplayed = 8;
            var lines = items
                .Take(maximumDisplayed)
                .Select(item =>
                    "· " + Path.GetFileName(item.Page.SourcePath) +
                    (item.Page.SourcePageNumber > 1 ||
                     item.Page.IsPdfPage
                        ? "（第" + item.Page.SourcePageNumber + "页）"
                        : string.Empty) +
                    "：" + reasonSelector(item))
                .ToList();
            if (items.Count > maximumDisplayed)
            {
                lines.Add(
                    "· 另有 " +
                    (items.Count - maximumDisplayed) +
                    " 张未展开");
            }
            return string.Join("\n", lines);
        }

        private static string BuildPageKey(string path, int pageNumber)
        {
            return (path ?? string.Empty) + "|" + pageNumber;
        }

        private bool HasActiveBatch()
        {
            return _batch != null &&
                _template != null &&
                _templateBitmap != null &&
                _batch.StudentPages != null &&
                _batch.StudentPages.Count > 0 &&
                string.Equals(
                    _batch.TemplateId,
                    _template.Id,
                    StringComparison.OrdinalIgnoreCase);
        }

        private bool EnsureCurrentBatchForAppend()
        {
            if (HasActiveBatch())
                return true;
            MessageBox.Show(
                this,
                "当前没有可追加的批次。\n\n" +
                "请先点击“批量导入练习（自动识别题号）”新建批次。",
                "需要当前批次",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return false;
        }

        private bool EnsureTemplate()
        {
            if (_template != null &&
                _templateBitmap != null &&
                !_templateRequiresRepair &&
                !_templateRequiresTeacherReview &&
                _template.Questions != null &&
                _template.Questions.Count > 0)
            {
                return true;
            }
            if (_templateRequiresRepair)
            {
                MessageBox.Show(
                    this,
                    "当前参考页的方向或题框尚未确认。\n\n" +
                    "请先点击“自动框题”，或手动新增题框后保存。",
                    "需要确认题框",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return false;
            }
            if (_templateRequiresTeacherReview)
            {
                MessageBox.Show(
                    this,
                    "当前显示的是候选题框。\n\n" +
                    "请逐题检查，确认无误后点击“保存题框”才能开始识别。",
                    "需要确认题框",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return false;
            }
            MessageBox.Show(
                this,
                "当前批次还没有参考页和题框。\n\n" +
                "请先批量导入已批改练习，软件会自动用首张建立参考页。",
                "需要参考页",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return false;
        }

        private async void SaveCurrentTemplate()
        {
            if (_template == null)
                return;
            var previousNotes = _template.Notes;
            var previousRepairState =
                _templateRequiresRepair;
            var previousReviewState =
                _templateRequiresTeacherReview;
            try
            {
                if (_template.Questions != null &&
                    _template.Questions.Count > 0)
                {
                    var cleanedNotes =
                        (_template.Notes ?? string.Empty)
                            .Replace(
                                OrientationVerifiedNote,
                                string.Empty)
                            .Replace(
                                TeacherReviewNote,
                                string.Empty)
                            .Trim();
                    _template.Notes =
                        OrientationVerifiedNote +
                        " 教师已检查并保存题框。" +
                        (cleanedNotes.Length == 0
                            ? string.Empty
                            : " " + cleanedNotes);
                }
                _template.UpdatedUtc = DateTime.UtcNow;
                await _store.SaveTemplateAsync(_template);
                if (_batch != null &&
                    string.Equals(
                        _batch.TemplateId,
                        _template.Id,
                        StringComparison.OrdinalIgnoreCase))
                {
                    _batch.Template = _template;
                    await _store.SaveBatchAsync(_batch);
                }
                _templateRequiresRepair =
                    _template.Questions == null ||
                    _template.Questions.Count == 0;
                _templateRequiresTeacherReview = false;
                RenderTemplateEditor();
                UpdateCommandState();
                SetProgress(
                    "题框已保存",
                    _template.Questions.Count +
                        " 个题框已绑定到当前批次参考页。",
                    100);
            }
            catch (Exception exception)
            {
                _template.Notes = previousNotes;
                _templateRequiresRepair =
                    previousRepairState;
                _templateRequiresTeacherReview =
                    previousReviewState;
                ShowError("保存题框失败", exception);
            }
        }

        private void ExportStatistics()
        {
            if (_batch == null || _batch.StudentPages.Count == 0)
            {
                MessageBox.Show(
                    this,
                    "尚无可导出的班级数据。",
                    "导出 Excel",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }
            try
            {
                var snapshot = StatisticsService.Calculate(_batch);
                var dialog = new SaveFileDialog
                {
                    Title = "导出班级统计",
                    Filter = "Excel 工作簿|*.xlsx",
                    AddExtension = true,
                    DefaultExt = ".xlsx",
                    FileName = "班级统计-" +
                        DateTime.Now.ToString("yyyyMMdd-HHmm") + ".xlsx"
                };
                if (dialog.ShowDialog(this) != true)
                    return;

                XlsxExporter.Export(dialog.FileName, snapshot);
                SetProgress(
                    "导出完成",
                    dialog.FileName,
                    100);
                MessageBox.Show(
                    this,
                    "Excel 已生成：\n" + dialog.FileName,
                    "导出完成",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception exception)
            {
                ShowError("导出失败", exception);
            }
        }

        private async void BeginClearLocalData()
        {
            if (_busy || _clearingLocalData)
                return;

            LocalDataUsage usage;
            SetBusy(true);
            SetProgress(
                "正在检查本地数据",
                "统计缓存、成绩和历史记录占用的空间……",
                10);
            try
            {
                usage = await _store.GetDataUsageAsync();
            }
            catch (Exception exception)
            {
                ShowError("无法统计本地数据", exception);
                SetProgress("检查失败", exception.Message, 0);
                return;
            }
            finally
            {
                SetBusy(false);
            }

            var choice = MessageBox.Show(
                this,
                "这会把软件恢复到初始状态，并永久删除：\n\n" +
                "· 当前和历史批次\n" +
                "· 每题、每位学生的统计成绩\n" +
                "· 人工改判、模板、异常记录\n" +
                "· 对齐图片、题目截图、PDF 拆页及后台缓存\n\n" +
                "预计释放：" + FormatStorageSize(usage.Bytes) +
                "（" + usage.FileCount + " 个文件）\n\n" +
                "不会删除原始 JPG、JPEG、PNG、PDF，也不会删除已经导出的 Excel。\n" +
                "清空后无法恢复，是否继续？",
                "一键清空本地数据",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (choice != MessageBoxResult.Yes)
            {
                SetProgress(
                    "已取消清空",
                    "本地数据没有发生变化。",
                    0);
                return;
            }

            _clearingLocalData = true;
            SetBusy(true);
            SetProgress(
                "正在清空本地数据",
                "正在删除软件生成的缓存和一次性统计记录……",
                45);
            try
            {
                var cleared = await _store.ClearAllDataAsync();
                ResetWorkspaceToInitialState();
                SetProgress(
                    "已恢复初始状态",
                    "已释放 " + FormatStorageSize(cleared.Bytes) +
                        "；原始照片、PDF 和已导出的 Excel 均未删除。",
                    0);
                MessageBox.Show(
                    this,
                    "清空完成。\n\n" +
                    "已删除 " + cleared.FileCount + " 个软件数据文件，释放 " +
                    FormatStorageSize(cleared.Bytes) + "。\n" +
                    "软件已恢复到刚打开时的初始状态。",
                    "一键清空完成",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception exception)
            {
                ShowError("清空本地数据失败", exception);
                SetProgress("清空失败", exception.Message, 0);
            }
            finally
            {
                _clearingLocalData = false;
                SetBusy(false);
            }
        }

        private void ResetWorkspaceToInitialState()
        {
            _batch = null;
            _template = null;
            _templateRequiresRepair = false;
            _templateRequiresTeacherReview = false;
            ReplaceTemplateBitmap(null);

            _studentRows.Clear();
            ClearStatistics();
            _galleryPanel.Children.Clear();
            _questionGrid.SelectedItem = null;
            _studentGrid.SelectedItem = null;
            _statsTabs.SelectedIndex = 0;

            _addRegionMode = false;
            _drawingRegion = false;
            _selectedRegion = null;
            _selectedRegionVisual = null;
            _dragRegion = null;
            _dragRegionVisual = null;
            _newRegionVisual = null;
            _editorCanvas.Cursor = Cursors.Arrow;
            _editorCanvas.Children.Clear();
            _editorImage.Source = null;
            _editorCanvas.Children.Add(_editorImage);

            ShowEmptyWorkspace();
            UpdateSummaryText();
            UpdateCommandState();
        }

        private static string FormatStorageSize(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L)
            {
                return (bytes / (1024.0 * 1024.0 * 1024.0))
                    .ToString("0.##") + " GB";
            }
            if (bytes >= 1024L * 1024L)
            {
                return (bytes / (1024.0 * 1024.0))
                    .ToString("0.##") + " MB";
            }
            if (bytes >= 1024L)
            {
                return (bytes / 1024.0).ToString("0.##") + " KB";
            }
            return bytes + " 字节";
        }

        private void CancelAnalysis()
        {
            if (_analysisCancellation != null)
            {
                _analysisCancellation.Cancel();
                SetProgress("正在取消", "等待当前页面安全结束……", _progress.Value);
            }
        }

        private void DisplaySelectedQuestion()
        {
            var selected = _questionGrid.SelectedItem as QuestionSummaryRow;
            if (selected == null)
                return;
            RenderQuestionGallery(selected.QuestionId, selected.QuestionLabel);
        }

        private void RefreshStudentRows()
        {
            _studentRows.Clear();
            if (_batch == null || _batch.StudentPages == null)
                return;
            for (var index = 0; index < _batch.StudentPages.Count; index++)
                _studentRows.Add(
                    new StudentListRow(_batch.StudentPages[index], index + 1));
            UpdateSummaryText();
        }

        private void RefreshStatistics()
        {
            ClearStatistics();
            if (_batch == null || _batch.Statistics == null)
                return;
            var snapshot = _batch.Statistics;
            foreach (var question in snapshot.QuestionSummaries)
                _questionRows.Add(new QuestionSummaryRow(question));
            foreach (var student in snapshot.StudentSummaries)
                _studentSummaryRows.Add(new StudentSummaryRow(student));
            for (var index = 0; index < snapshot.TopErrorQuestions.Count; index++)
                _topRows.Add(
                    new TopQuestionRow(snapshot.TopErrorQuestions[index], index + 1));
            foreach (var anomaly in snapshot.Anomalies)
                _anomalyRows.Add(new AnomalyRow(anomaly));
            _questionContext.Text = string.Format(
                "{0}人 · {1}题",
                snapshot.StudentCount,
                snapshot.QuestionCount);
        }

        private void ClearStatistics()
        {
            _questionRows.Clear();
            _studentSummaryRows.Clear();
            _topRows.Clear();
            _anomalyRows.Clear();
            _questionContext.Text = "尚未识别";
        }

        private void OnStudentCellEditEnding(
            object sender,
            DataGridCellEditEndingEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(async delegate
            {
                if (_batch == null || _clearingLocalData)
                    return;
                foreach (var row in _studentRows)
                    row.Page.StudentName = row.Name;
                await _store.SaveBatchAsync(_batch);
                if (_batch.Statistics != null)
                {
                    _batch.Statistics = StatisticsService.Calculate(_batch);
                    RefreshStatistics();
                }
            }));
        }

        private void UpdateSummaryText()
        {
            _templateSummary.Text = _template == null
                ? "尚未导入练习"
                : (_batch == null
                    ? _template.Name
                    : _batch.Name) +
                    " · " + _template.Questions.Count + " 道题";
            var count = _batch == null || _batch.StudentPages == null
                ? 0
                : _batch.StudentPages.Count;
            _batchSummary.Text = count + " / 150 张";
        }

        private void UpdateCommandState()
        {
            var hasTemplate = _template != null && _templateBitmap != null;
            var hasReliableTemplate =
                hasTemplate &&
                !_templateRequiresRepair &&
                !_templateRequiresTeacherReview &&
                _template.Questions != null &&
                _template.Questions.Count > 0;
            var hasStudents = HasActiveBatch();
            _importFilesButton.IsEnabled = !_busy && hasStudents;
            _importFolderButton.IsEnabled = !_busy;
            _createTemplateButton.IsEnabled = !_busy;
            _analyzeButton.IsEnabled =
                !_busy && hasReliableTemplate && hasStudents;
            _exportButton.IsEnabled = !_busy &&
                _batch != null &&
                _batch.Statistics != null;
            _clearDataButton.IsEnabled = !_busy && !_clearingLocalData;
            SetTemplateToolsEnabled(!_busy && hasTemplate);
            _cancelButton.Visibility = _analysisCancellation == null
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void SetBusy(bool value)
        {
            _busy = value;
            UpdateCommandState();
        }

        private void ReplaceTemplateBitmap(Bitmap bitmap)
        {
            var previous = _templateBitmap;
            _templateBitmap = bitmap;
            if (previous != null)
                previous.Dispose();
        }

        private static T CloneDataContract<T>(T value)
            where T : class
        {
            if (value == null)
                return null;
            var serializer =
                new DataContractSerializer(typeof(T));
            using (var buffer = new MemoryStream())
            {
                serializer.WriteObject(buffer, value);
                buffer.Position = 0;
                return serializer.ReadObject(buffer) as T;
            }
        }

        private static Task<Bitmap>
            CreateAndSaveOrientedReferenceAsync(
                string sourcePath,
                int rotationDegrees,
                string destinationPath)
        {
            return Task.Run(() =>
            {
                Bitmap upright = null;
                try
                {
                    using (var source =
                        LoadBitmapUnlocked(sourcePath))
                    {
                        upright =
                            ReferenceOrientationSelector
                                .CreateRotatedCopy(
                                    source,
                                    rotationDegrees);
                    }
                    upright.Save(
                        destinationPath,
                        System.Drawing.Imaging.ImageFormat.Png);
                    return upright;
                }
                catch
                {
                    if (upright != null)
                        upright.Dispose();
                    try
                    {
                        if (File.Exists(destinationPath))
                            File.Delete(destinationPath);
                    }
                    catch
                    {
                        // Failed reference creation should leave no
                        // app-owned partial file when possible.
                    }
                    throw;
                }
            });
        }

        private void TryCleanupStagedTemplate(
            TemplateDefinition template,
            string generatedReferencePath)
        {
            if (template != null &&
                !string.IsNullOrWhiteSpace(template.Id))
            {
                try
                {
                    _store.DeleteTemplateAsync(
                            template.Id,
                            CancellationToken.None)
                        .GetAwaiter()
                        .GetResult();
                }
                catch
                {
                    // Cleanup must not hide the original save failure.
                }
            }
            if (!string.IsNullOrWhiteSpace(
                generatedReferencePath))
            {
                try
                {
                    if (File.Exists(generatedReferencePath))
                        File.Delete(generatedReferencePath);
                }
                catch
                {
                    // One-click local cleanup can remove a rare leftover.
                }
            }
        }

        private static void ShowError(string title, Exception exception)
        {
            MessageBox.Show(
                title + "：\n" + exception.Message,
                "练习批改统计",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        private sealed class ImportedPageQualityCheck
        {
            public ImportedPage Page { get; set; }

            public PageQualityInspection Inspection { get; set; }
        }
    }
}
