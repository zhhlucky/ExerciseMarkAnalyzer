using ExerciseMarkAnalyzer.Core;
using ExerciseMarkAnalyzer.UI;
using System;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Bitmap = System.Drawing.Bitmap;
using DrawingImage = System.Drawing.Image;
using PixelFormat = System.Drawing.Imaging.PixelFormat;
using Rectangle = System.Drawing.Rectangle;

namespace ExerciseMarkAnalyzer
{
    public sealed partial class MainWindow
    {
        private async void BeginAnalysis()
        {
            if (_busy || !EnsureTemplate())
                return;
            if (_batch == null || _batch.StudentPages.Count == 0)
            {
                MessageBox.Show(
                    this,
                    "请先导入全班练习。",
                    "开始识别",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }
            if (_template.Questions == null ||
                !_template.Questions.Any(item => item.Enabled))
            {
                MessageBox.Show(
                    this,
                    "模板中没有启用的题框，请先自动框题或手动新增。",
                    "开始识别",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            _analysisCancellation = new CancellationTokenSource();
            _batch.Statistics = null;
            if (_batch.Anomalies == null)
                _batch.Anomalies = new System.Collections.Generic.List<AnomalyRecord>();
            else
                _batch.Anomalies.Clear();
            foreach (var page in _batch.StudentPages)
            {
                ResetStudentPageForAnalysis(page);
                page.Status = PageProcessingStatus.Pending;
            }
            ClearStatistics();
            RefreshStudentRows();
            SetBusy(true);
            var cancellationToken = _analysisCancellation.Token;
            var total = _batch.StudentPages.Count;
            SetProgress(
                "正在校正页面……",
                "第 0 / " + total + " 张",
                0);
            try
            {
                _batch.Template = _template;
                _batch.TemplateId = _template.Id;
                var workers = Math.Min(
                    4,
                    Math.Max(1, Environment.ProcessorCount - 1));

                // Phase 1: align and persist each page. Parallelism is
                // deliberately bounded; a 100-page batch never creates 100
                // image-processing threads or keeps 100 bitmaps in memory.
                var alignedCompleted = 0;
                await Task.Run(delegate
                {
                    var options = new ParallelOptions
                    {
                        CancellationToken = cancellationToken,
                        MaxDegreeOfParallelism = workers
                    };
                    Parallel.ForEach(
                        _batch.StudentPages,
                        options,
                        delegate(StudentPage page)
                        {
                            options.CancellationToken.ThrowIfCancellationRequested();
                            AlignStudentPage(page, options.CancellationToken);
                            var current = Interlocked.Increment(
                                ref alignedCompleted);
                            Dispatcher.BeginInvoke(new Action(delegate
                            {
                                var percent = current * 55.0 / total;
                                var row = _studentRows.FirstOrDefault(
                                    item => item.Page.Id == page.Id);
                                if (row != null)
                                    row.Refresh();
                                SetProgress(
                                    "正在校正页面……",
                                    string.Format(
                                        "第 {0} / {1} 张 · 页面校正 {2:0}%",
                                        current,
                                        total,
                                        percent),
                                    percent);
                            }));
                        });
                }, cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();
                var successfullyAligned = _batch.StudentPages
                    .Where(item =>
                        item.Status == PageProcessingStatus.Processing &&
                        item.Alignment != null &&
                        !string.IsNullOrWhiteSpace(
                            item.Alignment.CacheKey))
                    .ToList();
                var consensusAligned = successfullyAligned
                    .Where(item => item.Alignment.IsSuccessful)
                    .ToList();
                if (consensusAligned.Count < 3)
                {
                    // On an unusually difficult batch there may be fewer
                    // than three high-confidence pages. Classification still
                    // covers every usable page; only the optional printed-red
                    // consensus falls back to all aligned caches.
                    consensusAligned = successfullyAligned;
                }

                // Phase 2: build a page-coordinate consensus of stable red
                // print. The builder samples at most 32 cached pages and opens
                // each image separately.
                SetProgress(
                    "正在过滤固定印刷颜色……",
                    string.Format(
                        "从 {0} 张高置信校正页面中建立红色印刷共识",
                        consensusAligned.Count),
                    55);
                RedSuppressionMask printedRedMask = null;
                Exception printedRedMaskError = null;
                try
                {
                    var alignedPaths = consensusAligned
                        .Select(item => item.Alignment.CacheKey)
                        .ToList();
                    printedRedMask = await Task.Run(
                        delegate
                        {
                            return BatchPrintedRedMask.Build(
                                alignedPaths,
                                cancellationToken);
                        },
                        cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    // Consensus suppression is an accuracy enhancement. A
                    // failure here must not discard otherwise usable aligned
                    // pages; continue without suppression and retain a clear
                    // batch-level anomaly for review.
                    printedRedMaskError = exception;
                    _batch.Anomalies.Add(new AnomalyRecord
                    {
                        Kind = AnomalyKind.ProcessingFailed,
                        StudentName = "整批",
                        Message = "固定印刷红色过滤不可用：" +
                                  exception.Message,
                        Confidence = 0,
                        RequiresReview = true
                    });
                }

                SetProgress(
                    printedRedMaskError == null
                        ? "固定印刷颜色过滤完成"
                        : "固定印刷颜色过滤已跳过",
                    printedRedMask == null
                        ? (printedRedMaskError == null
                            ? "有效样本少于 3 张，继续按普通红笔规则识别。"
                            : "将按普通红笔规则继续识别。")
                        : "已建立保守批次共识；无法可靠区分的印刷彩色区域仍会列入复核。",
                    60);

                // Phase 3: classify the successful aligned pages. The same
                // four-worker ceiling applies, and every worker loads only its
                // current cached page.
                var classifiedCompleted = 0;
                var classificationTotal = successfullyAligned.Count;
                if (classificationTotal > 0)
                {
                    await Task.Run(delegate
                    {
                        var options = new ParallelOptions
                        {
                            CancellationToken = cancellationToken,
                            MaxDegreeOfParallelism = workers
                        };
                        Parallel.ForEach(
                            successfullyAligned,
                            options,
                            delegate(StudentPage page)
                            {
                                options.CancellationToken
                                    .ThrowIfCancellationRequested();
                                ClassifyStudentPage(
                                    page,
                                    printedRedMask,
                                    options.CancellationToken);
                                var current = Interlocked.Increment(
                                    ref classifiedCompleted);
                                Dispatcher.BeginInvoke(new Action(delegate
                                {
                                    var percent = 60.0 +
                                        current * 40.0 /
                                        classificationTotal;
                                    var row = _studentRows.FirstOrDefault(
                                        item => item.Page.Id == page.Id);
                                    if (row != null)
                                        row.Refresh();
                                    SetProgress(
                                        "正在逐题判别……",
                                        string.Format(
                                            "第 {0} / {1} 张 · 已完成 {2:0}%",
                                            current,
                                            classificationTotal,
                                            percent),
                                        percent);
                                }));
                            });
                    }, cancellationToken);
                }

                _batch.Statistics = StatisticsService.Calculate(_batch);
                _store.SaveBatch(_batch);
                RefreshStudentRows();
                RefreshStatistics();
                var failed = _batch.StudentPages.Count(
                    item => item.Status == PageProcessingStatus.Failed);
                var recognized = _batch.StudentPages.Count(
                    item => item.Status == PageProcessingStatus.Completed);
                SetProgress(
                    "识别完成",
                    string.Format(
                        "已判别 {0} / {1} 张，{2} 个异常待复核。",
                        recognized,
                        total,
                        _batch.Statistics.Anomalies.Count),
                    100);
                if (failed > 0)
                {
                    MessageBox.Show(
                        this,
                        failed + " 张页面处理失败，已列入“异常”页签。",
                        "识别完成",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }
            catch (OperationCanceledException)
            {
                foreach (var page in _batch.StudentPages.Where(
                    item => item.Status == PageProcessingStatus.Processing))
                {
                    page.Status = PageProcessingStatus.Cancelled;
                }
                _store.SaveBatch(_batch);
                RefreshStudentRows();
                SetProgress(
                    "识别已取消",
                    "已完成的结果已经保留，可稍后重新开始。",
                    _progress.Value);
            }
            catch (Exception exception)
            {
                foreach (var page in _batch.StudentPages.Where(
                    item => item.Status == PageProcessingStatus.Processing))
                {
                    page.Status = PageProcessingStatus.Failed;
                    page.FailureMessage = exception.Message;
                    AddProcessingFailure(page, exception.Message);
                }
                _store.SaveBatch(_batch);
                RefreshStudentRows();
                ShowError("批量识别失败", exception);
                SetProgress("识别失败", exception.Message, _progress.Value);
            }
            finally
            {
                _analysisCancellation.Dispose();
                _analysisCancellation = null;
                SetBusy(false);
            }
        }

        private void AlignStudentPage(
            StudentPage page,
            CancellationToken cancellationToken)
        {
            page.Status = PageProcessingStatus.Processing;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                Bitmap template;
                // System.Drawing.Image instances are not safe for concurrent
                // reads. Clone the shared editor bitmap under a short lock so
                // each worker owns an independent GDI+ image.
                lock (_templateBitmap)
                {
                    template = new Bitmap(_templateBitmap);
                }
                using (var source = LoadBitmapUnlocked(page.ImagePath))
                using (template)
                using (var aligned = PageAligner.Align(source, template))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (aligned.Image == null)
                    {
                        throw new InvalidOperationException(
                            "页面校正未生成可用图像。");
                    }
                    if (!aligned.IsSuccessful)
                    {
                        throw new InvalidOperationException(
                            string.IsNullOrWhiteSpace(aligned.Message)
                                ? "页面校正失败。"
                                : aligned.Message);
                    }
                    var cacheRoot = _store.GetBatchImportCacheDirectory(_batch.Id);
                    var alignedDirectory = Path.Combine(cacheRoot, "Aligned");
                    Directory.CreateDirectory(alignedDirectory);
                    var alignedPath = Path.Combine(
                        alignedDirectory,
                        page.Id + ".png");
                    // Keep the aligned recognition source lossless. A real
                    // steel-pen/ballpoint trace can be only 1-2 pixels wide;
                    // a second JPEG encode may erase its chroma before the
                    // red-mask classifier sees it.
                    SavePng(aligned.Image, alignedPath);

                    var minimum = _template.Alignment == null
                        ? 0.45
                        : _template.Alignment.MinimumConfidence;
                    var confidenceAccepted =
                        aligned.Confidence >= minimum;
                    var persistedAlignment = new AlignmentResult
                    {
                        IsSuccessful = confidenceAccepted,
                        Confidence = aligned.Confidence,
                        RotationDegrees = aligned.OrientationDegrees,
                        CacheKey = alignedPath,
                        Warning = confidenceAccepted
                            ? null
                            : string.IsNullOrWhiteSpace(aligned.Message)
                                ? "页面已校正，但置信度较低，建议复核。"
                                : aligned.Message
                    };
                    if (aligned.Corners != null)
                    {
                        foreach (var point in aligned.Corners)
                        {
                            persistedAlignment.DetectedCorners.Add(
                                new NormalizedPoint(
                                    point.X / Math.Max(1.0, source.Width),
                                    point.Y / Math.Max(1.0, source.Height)));
                        }
                    }
                    page.Alignment = persistedAlignment;

                    if (!confidenceAccepted)
                    {
                        page.Anomalies.Add(new AnomalyRecord
                        {
                            Kind = AnomalyKind.AlignmentFailed,
                            StudentPageId = page.Id,
                            StudentName = page.StudentName,
                            Message = persistedAlignment.Warning,
                            Confidence = persistedAlignment.Confidence,
                            RequiresReview = true
                        });
                    }
                }
            }
            catch (OperationCanceledException)
            {
                page.Status = PageProcessingStatus.Cancelled;
                throw;
            }
            catch (Exception exception)
            {
                page.Status = PageProcessingStatus.Failed;
                page.FailureMessage = exception.Message;
                AddProcessingFailure(page, exception.Message);
            }
        }

        private void ClassifyStudentPage(
            StudentPage page,
            RedSuppressionMask printedRedMask,
            CancellationToken cancellationToken)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (page.Alignment == null ||
                    string.IsNullOrWhiteSpace(page.Alignment.CacheKey))
                {
                    throw new InvalidOperationException(
                        "页面没有可用于逐题识别的校正缓存。");
                }

                var cacheRoot = _store.GetBatchImportCacheDirectory(_batch.Id);
                var cropDirectory = Path.Combine(
                    cacheRoot,
                    "Crops",
                    page.Id);
                Directory.CreateDirectory(cropDirectory);
                using (var alignedImage = LoadBitmapUnlocked(
                    page.Alignment.CacheKey))
                {
                    foreach (var question in _template.Questions
                        .Where(item => item.Enabled)
                        .OrderBy(item => item.SortOrder))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var evaluated = printedRedMask == null
                            ? QuestionEvaluationService.Evaluate(
                                alignedImage,
                                question)
                            : QuestionEvaluationService.Evaluate(
                                alignedImage,
                                question,
                                printedRedMask,
                                1);
                        foreach (QuestionResult result in evaluated)
                        {
                            QuestionRegion resultRegion =
                                result.IsAnswerArea
                                    ? QuestionEvaluationService.FindRegion(
                                        new[] { question },
                                        result.QuestionId)
                                    : question;
                            if (resultRegion == null)
                            {
                                resultRegion = question;
                            }
                            var cropPath = Path.Combine(
                                cropDirectory,
                                result.QuestionId + ".png");
                            using (var crop = CropRegion(
                                alignedImage,
                                resultRegion.Bounds,
                                0.006))
                            {
                                // Preserve the same thin trace in the
                                // teacher's review preview instead of hiding
                                // it in JPEG colour subsampling.
                                SavePng(crop, cropPath);
                            }
                            result.CropImagePath = cropPath;
                            page.QuestionResults.Add(result);

                            if (result.RequiresReview)
                            {
                                page.Anomalies.Add(new AnomalyRecord
                                {
                                    Kind =
                                        AnomalyKind.UncertainRecognition,
                                    StudentPageId = page.Id,
                                    StudentName = page.StudentName,
                                    QuestionId = result.QuestionId,
                                    QuestionNumber =
                                        result.QuestionNumber,
                                    Message =
                                        result.RecognitionNote,
                                    Confidence =
                                        result.Confidence,
                                    RequiresReview = true
                                });
                            }
                        }
                    }
                }
                page.Status = PageProcessingStatus.Completed;
            }
            catch (OperationCanceledException)
            {
                page.Status = PageProcessingStatus.Cancelled;
                throw;
            }
            catch (Exception exception)
            {
                page.Status = PageProcessingStatus.Failed;
                page.FailureMessage = exception.Message;
                AddProcessingFailure(page, exception.Message);
            }
        }

        private static void AddProcessingFailure(
            StudentPage page,
            string message)
        {
            if (page == null)
                return;
            if (page.Anomalies == null)
            {
                page.Anomalies =
                    new System.Collections.Generic.List<AnomalyRecord>();
            }
            if (page.Anomalies.Any(item =>
                item != null &&
                item.Kind == AnomalyKind.ProcessingFailed))
            {
                return;
            }
            page.Anomalies.Add(new AnomalyRecord
            {
                Kind = AnomalyKind.ProcessingFailed,
                StudentPageId = page.Id,
                StudentName = page.StudentName,
                Message = message,
                Confidence = 0,
                RequiresReview = true
            });
        }

        private static void ResetStudentPageForAnalysis(StudentPage page)
        {
            if (page == null)
                return;
            page.FailureMessage = null;
            page.Alignment = null;
            if (page.QuestionResults == null)
                page.QuestionResults = new System.Collections.Generic.List<QuestionResult>();
            else
                page.QuestionResults.Clear();
            if (page.Anomalies == null)
                page.Anomalies = new System.Collections.Generic.List<AnomalyRecord>();
            else
                page.Anomalies.Clear();
        }

        private void RenderQuestionGallery(
            string questionId,
            string questionLabel)
        {
            if (_batch == null || string.IsNullOrWhiteSpace(questionId))
                return;
            var question = QuestionEvaluationService.FindRegion(
                _template.Questions,
                questionId);
            if (question == null)
                return;

            _galleryPanel.Children.Clear();
            foreach (var page in _batch.StudentPages)
            {
                var result = page.QuestionResults.FirstOrDefault(
                    item => string.Equals(
                        item.QuestionId,
                        questionId,
                        StringComparison.OrdinalIgnoreCase));
                _galleryPanel.Children.Add(
                    CreateGalleryCard(page, question, result));
            }
            ShowQuestionGallery();
            _questionContext.Text = questionLabel +
                " · " + _batch.StudentPages.Count + " 人";
            SetProgress(
                "正在复核 " + questionLabel,
                "绿色为正确，红色为错误；单击卡片即可人工改判。",
                100);
        }

        private Border CreateGalleryCard(
            StudentPage page,
            QuestionRegion question,
            QuestionResult result)
        {
            var resolved = result != null && result.IsResolved;
            var correct = resolved && result.IsCorrect;
            var color = !resolved
                ? Palette.Warning
                : correct ? Palette.Success : Palette.Danger;
            var soft = !resolved
                ? Palette.WarningSoft
                : correct ? Palette.SuccessSoft : Palette.DangerSoft;

            var image = new Image
            {
                Stretch = Stretch.Uniform,
                Margin = new Thickness(4),
                Source = result != null &&
                    !string.IsNullOrWhiteSpace(result.CropImagePath) &&
                    File.Exists(result.CropImagePath)
                    ? LoadImageSource(result.CropImagePath, 260)
                    : null
            };
            var imageHost = new Border
            {
                Height = 108,
                Background = Brushes.White,
                Child = image
            };
            var footer = new Grid
            {
                Height = 42,
                Background = soft,
                Margin = new Thickness(0)
            };
            footer.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });
            footer.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = GridLength.Auto
            });
            var name = new TextBlock
            {
                Text = page.StudentName,
                Foreground = Palette.Text,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 5, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            footer.Children.Add(name);
            var decision = new TextBlock
            {
                Text = !resolved ? "待复核" : correct ? "正确" : "错误",
                Foreground = color,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 8, 0)
            };
            Grid.SetColumn(decision, 1);
            footer.Children.Add(decision);

            var content = new StackPanel();
            content.Children.Add(imageHost);
            content.Children.Add(footer);
            var card = new Border
            {
                Width = 182,
                Height = 156,
                Margin = new Thickness(5),
                Background = Brushes.White,
                BorderBrush = color,
                BorderThickness = new Thickness(3),
                CornerRadius = new CornerRadius(7),
                ClipToBounds = true,
                Cursor = Cursors.Hand,
                ToolTip = result == null
                    ? "没有识别结果"
                    : result.RecognitionNote +
                        "\n置信度：" +
                        (result.Confidence * 100.0).ToString("0") +
                        "%\n单击改判",
                Tag = new GalleryTag
                {
                    Student = page,
                    Result = result,
                    Region = question
                },
                Child = content
            };
            if (result != null)
                card.MouseLeftButtonUp += OnGalleryCardClicked;
            return card;
        }

        private async void OnGalleryCardClicked(
            object sender,
            MouseButtonEventArgs e)
        {
            if (_busy || _batch == null)
                return;
            var card = sender as Border;
            var tag = card == null ? null : card.Tag as GalleryTag;
            if (tag == null || tag.Result == null)
                return;
            try
            {
                var next = !tag.Result.IsCorrect;
                _batch.Statistics = StatisticsService.ApplyManualCorrection(
                    _batch,
                    tag.Student.Id,
                    tag.Region.Id,
                    next,
                    "教师在逐题预览中人工改判");
                await _store.SaveBatchAsync(_batch);
                RefreshStatistics();
                RenderQuestionGallery(
                    tag.Region.Id,
                    string.IsNullOrWhiteSpace(tag.Region.DisplayName)
                        ? "第" + tag.Region.Number + "题"
                        : tag.Region.DisplayName);
                SetProgress(
                    "人工校正已保存",
                    tag.Student.StudentName + " · " +
                        tag.Region.DisplayName + " → " +
                        (next ? "正确" : "错误"),
                    100);
            }
            catch (Exception exception)
            {
                ShowError("人工校正失败", exception);
            }
        }

        private static Bitmap LoadBitmapUnlocked(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new FileNotFoundException("找不到练习图片。", path);
            using (var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite))
            using (var image = DrawingImage.FromStream(stream, true, true))
            {
                return new Bitmap(image);
            }
        }

        private static Bitmap CropRegion(
            Bitmap source,
            NormalizedRectangle region,
            double padding)
        {
            var bounds = region.Clamp();
            var left = Math.Max(0.0, bounds.X - padding);
            var top = Math.Max(0.0, bounds.Y - padding);
            var right = Math.Min(1.0, bounds.Right + padding);
            var bottom = Math.Min(1.0, bounds.Bottom + padding);
            var x = Math.Max(
                0,
                Math.Min(source.Width - 1, (int)Math.Floor(left * source.Width)));
            var y = Math.Max(
                0,
                Math.Min(source.Height - 1, (int)Math.Floor(top * source.Height)));
            var width = Math.Max(
                1,
                Math.Min(
                    source.Width - x,
                    (int)Math.Ceiling((right - left) * source.Width)));
            var height = Math.Max(
                1,
                Math.Min(
                    source.Height - y,
                    (int)Math.Ceiling((bottom - top) * source.Height)));
            return source.Clone(
                new Rectangle(x, y, width, height),
                PixelFormat.Format24bppRgb);
        }

        private static void SavePng(Bitmap bitmap, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            bitmap.Save(path, ImageFormat.Png);
        }

        private static BitmapSource LoadImageSource(
            string path,
            int decodePixelWidth)
        {
            using (var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite))
            {
                var source = new BitmapImage();
                source.BeginInit();
                source.CacheOption = BitmapCacheOption.OnLoad;
                source.DecodePixelWidth = decodePixelWidth;
                source.StreamSource = stream;
                source.EndInit();
                source.Freeze();
                return source;
            }
        }
    }
}
