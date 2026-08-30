using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ExerciseMarkAnalyzer.Core
{
    public sealed class TwoColumnQuestionAnchorDetectionResult
    {
        public TwoColumnQuestionAnchorDetectionResult()
        {
            Anchors = new List<QuestionAnchor>();
            Message = string.Empty;
        }

        public List<QuestionAnchor> Anchors { get; internal set; }

        public int LeftAnchorCount { get; internal set; }

        public int RightAnchorCount { get; internal set; }

        public bool OcrAvailable { get; internal set; }

        public bool UsedLayoutFallback { get; internal set; }

        public string Message { get; internal set; }

        public bool HasBothColumns
        {
            get
            {
                return LeftAnchorCount > 0 &&
                    RightAnchorCount > 0;
            }
        }
    }

    /// <summary>
    /// Runs the existing single-column number detector once per side of a
    /// balanced portrait two-column sheet, then maps both result sets back to
    /// full-page coordinates in left-column reading order.
    /// </summary>
    public static class TwoColumnQuestionAnchorDetector
    {
        public static async Task<TwoColumnQuestionAnchorDetectionResult>
            DetectAsync(
                string imagePath,
                double split,
                string temporaryDirectory,
                CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                throw new ArgumentException(
                    "双栏检测图像路径不能为空。",
                    "imagePath");
            }
            if (split < 0.30 || split > 0.70)
            {
                throw new ArgumentOutOfRangeException(
                    "split",
                    "双栏分隔位置必须位于页面中央区域。");
            }
            if (string.IsNullOrWhiteSpace(temporaryDirectory))
            {
                throw new ArgumentException(
                    "双栏检测临时目录不能为空。",
                    "temporaryDirectory");
            }

            var fullPath = Path.GetFullPath(imagePath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException(
                    "找不到双栏参考页。",
                    fullPath);
            }
            var tempRoot = Path.GetFullPath(temporaryDirectory);
            Directory.CreateDirectory(tempRoot);
            var token = Guid.NewGuid().ToString("N");
            var leftPath = Path.Combine(
                tempRoot,
                ".two-column-left-" + token + ".png");
            var rightPath = Path.Combine(
                tempRoot,
                ".two-column-right-" + token + ".png");

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (var source = LoadBitmapUnlocked(fullPath))
                {
                    var splitX = Math.Max(
                        1,
                        Math.Min(
                            source.Width - 1,
                            (int)Math.Round(source.Width * split)));
                    using (var left = source.Clone(
                        new Rectangle(
                            0,
                            0,
                            splitX,
                            source.Height),
                        PixelFormat.Format24bppRgb))
                    using (var right = source.Clone(
                        new Rectangle(
                            splitX,
                            0,
                            source.Width - splitX,
                            source.Height),
                        PixelFormat.Format24bppRgb))
                    {
                        left.Save(leftPath, ImageFormat.Png);
                        right.Save(rightPath, ImageFormat.Png);
                    }
                }

                var leftTask = QuestionAnchorDetector.DetectAsync(
                    leftPath,
                    cancellationToken);
                var rightTask = QuestionAnchorDetector.DetectAsync(
                    rightPath,
                    cancellationToken);
                await Task.WhenAll(leftTask, rightTask)
                    .ConfigureAwait(false);
                var leftResult = await leftTask.ConfigureAwait(false);
                var rightResult = await rightTask.ConfigureAwait(false);

                var anchors = new List<QuestionAnchor>();
                anchors.AddRange(
                    (leftResult.Anchors ??
                     new List<QuestionAnchor>())
                    .Select(item =>
                        MapAnchor(item, 0, split)));
                anchors.AddRange(
                    (rightResult.Anchors ??
                     new List<QuestionAnchor>())
                    .Select(item =>
                        MapAnchor(item, split, 1.0 - split)));
                EnsureUniqueLabels(anchors);

                return new TwoColumnQuestionAnchorDetectionResult
                {
                    Anchors = anchors,
                    LeftAnchorCount =
                        leftResult.Anchors == null
                            ? 0
                            : leftResult.Anchors.Count,
                    RightAnchorCount =
                        rightResult.Anchors == null
                            ? 0
                            : rightResult.Anchors.Count,
                    OcrAvailable =
                        leftResult.OcrAvailable ||
                        rightResult.OcrAvailable,
                    UsedLayoutFallback =
                        leftResult.UsedLayoutFallback ||
                        rightResult.UsedLayoutFallback,
                    Message =
                        "已按A3/双栏阅读顺序分别识别左右题号。"
                };
            }
            finally
            {
                TryDelete(leftPath);
                TryDelete(rightPath);
            }
        }

        private static QuestionAnchor MapAnchor(
            QuestionAnchor source,
            double offsetX,
            double scaleX)
        {
            return new QuestionAnchor
            {
                Label = source.Label,
                LocalLabel = source.LocalLabel,
                Level = source.Level,
                AnchorBounds = MapRectangle(
                    source.AnchorBounds,
                    offsetX,
                    scaleX),
                Bounds = MapRectangle(
                    source.Bounds,
                    offsetX,
                    scaleX),
                Confidence = source.Confidence,
                Source = source.Source,
                RawText = source.RawText
            };
        }

        private static NormalizedRectangle MapRectangle(
            NormalizedRectangle source,
            double offsetX,
            double scaleX)
        {
            return new NormalizedRectangle(
                offsetX + source.X * scaleX,
                source.Y,
                source.Width * scaleX,
                source.Height).Clamp();
        }

        private static void EnsureUniqueLabels(
            IList<QuestionAnchor> anchors)
        {
            var used = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < anchors.Count; index++)
            {
                var anchor = anchors[index];
                var label = anchor.Label ?? string.Empty;
                if (label.Length > 0 && used.Add(label))
                {
                    continue;
                }
                anchor.Label = (index + 1).ToString();
                anchor.LocalLabel = anchor.Label;
                used.Add(anchor.Label);
            }
        }

        private static Bitmap LoadBitmapUnlocked(string path)
        {
            using (var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            using (var source = Image.FromStream(stream, true, true))
            {
                return new Bitmap(source);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // A failed temporary-file cleanup must not hide a valid result.
            }
        }
    }
}
