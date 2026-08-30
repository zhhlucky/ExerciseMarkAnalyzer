using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ExerciseMarkAnalyzer.Core
{
    public sealed class ReferenceOrientationCandidate
    {
        public int AppliedRotationDegrees { get; internal set; }

        public int AnchorCount { get; internal set; }

        public int PrimaryAnchorCount { get; internal set; }

        public int SecondaryAnchorCount { get; internal set; }

        public int TrustedAnchorCount { get; internal set; }

        public int OcrAnchorCount { get; internal set; }

        public double SequenceQuality { get; internal set; }

        public double VerticalCoverage { get; internal set; }

        public double AverageConfidence { get; internal set; }

        public double Score { get; internal set; }

        public bool IsEligible { get; internal set; }

        public QuestionAnchorDetectionResult AnchorDetection
        {
            get;
            internal set;
        }

        public QuestionDetectionResult LayoutDetection
        {
            get;
            internal set;
        }
    }

    public sealed class ReferenceOrientationResult
    {
        public ReferenceOrientationResult()
        {
            Candidates = new List<ReferenceOrientationCandidate>();
            Message = string.Empty;
        }

        public bool IsAccepted { get; internal set; }

        public int AppliedRotationDegrees
        {
            get
            {
                return Best == null
                    ? 0
                    : Best.AppliedRotationDegrees;
            }
        }

        public double OrientationConfidence { get; internal set; }

        public double Margin { get; internal set; }

        public bool UsedDeclaredUprightFallback
        {
            get;
            internal set;
        }

        public ReferenceOrientationCandidate Best
        {
            get;
            internal set;
        }

        public ReferenceOrientationCandidate RunnerUp
        {
            get;
            internal set;
        }

        public List<ReferenceOrientationCandidate> Candidates
        {
            get;
            internal set;
        }

        public string Message { get; internal set; }
    }

    /// <summary>
    /// Selects the upright content direction for the first/reference page.
    /// It is intentionally independent from PageAligner: at this stage there
    /// is no trustworthy template yet.
    /// </summary>
    public static class ReferenceOrientationSelector
    {
        private const int ProbeLongEdge = 2600;

        public static Task<ReferenceOrientationResult> SelectAsync(
            string imagePath,
            string temporaryDirectory,
            CancellationToken cancellationToken)
        {
            return SelectAsync(
                imagePath,
                temporaryDirectory,
                cancellationToken,
                false);
        }

        public static Task<ReferenceOrientationResult> SelectAsync(
            string imagePath,
            string temporaryDirectory,
            CancellationToken cancellationToken,
            bool allowDeclaredUprightFallback)
        {
            return Task.Run(
                () => SelectCoreAsync(
                    imagePath,
                    temporaryDirectory,
                    cancellationToken,
                    allowDeclaredUprightFallback),
                cancellationToken);
        }

        private static async Task<ReferenceOrientationResult>
            SelectCoreAsync(
                string imagePath,
                string temporaryDirectory,
                CancellationToken cancellationToken,
                bool allowDeclaredUprightFallback)
        {
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                throw new ArgumentException(
                    "参考页路径不能为空。",
                    "imagePath");
            }
            if (string.IsNullOrWhiteSpace(temporaryDirectory))
            {
                throw new ArgumentException(
                    "方向检测临时目录不能为空。",
                    "temporaryDirectory");
            }

            var fullPath = Path.GetFullPath(imagePath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException(
                    "找不到参考页。",
                    fullPath);
            }
            var parent = Path.GetFullPath(temporaryDirectory);
            Directory.CreateDirectory(parent);
            var work = Path.Combine(
                parent,
                ".orientation-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);

            try
            {
                var candidates =
                    new List<ReferenceOrientationCandidate>();
                Bitmap probe;
                bool sourceIsPortrait;
                using (var source = LoadBitmapUnlocked(fullPath))
                {
                    sourceIsPortrait =
                        source.Height > source.Width;
                    probe = CreateProbeBitmap(source);
                }
                using (probe)
                {
                    foreach (var rotation in
                        new[] { 0, 90, 180, 270 })
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var candidatePath = Path.Combine(
                            work,
                            "candidate-" + rotation + ".png");
                        QuestionDetectionResult layout;
                        using (var candidate = CreateRotatedCopy(
                            probe,
                            rotation))
                        {
                            candidate.Save(
                                candidatePath,
                                ImageFormat.Png);
                            layout =
                                QuestionDetector.DetectDetailed(candidate);
                        }

                        try
                        {
                            var anchors =
                                await QuestionAnchorDetector.DetectAsync(
                                        candidatePath,
                                        cancellationToken)
                                    .ConfigureAwait(false);
                            candidates.Add(Evaluate(
                                rotation,
                                anchors,
                                layout));
                        }
                        finally
                        {
                            TryDelete(candidatePath);
                        }
                    }
                }

                return SelectWinner(
                    candidates,
                    allowDeclaredUprightFallback &&
                        sourceIsPortrait);
            }
            finally
            {
                TryDeleteDirectory(work);
            }
        }

        public static Bitmap CreateRotatedCopy(
            Bitmap source,
            int appliedRotationDegrees)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }
            var copy = new Bitmap(source);
            switch (NormalizeRotation(appliedRotationDegrees))
            {
                case 0:
                    break;
                case 90:
                    copy.RotateFlip(
                        RotateFlipType.Rotate90FlipNone);
                    break;
                case 180:
                    copy.RotateFlip(
                        RotateFlipType.Rotate180FlipNone);
                    break;
                case 270:
                    copy.RotateFlip(
                        RotateFlipType.Rotate270FlipNone);
                    break;
                default:
                    copy.Dispose();
                    throw new ArgumentOutOfRangeException(
                        "appliedRotationDegrees");
            }
            return copy;
        }

        private static ReferenceOrientationCandidate Evaluate(
            int rotation,
            QuestionAnchorDetectionResult anchors,
            QuestionDetectionResult layout)
        {
            var all = anchors == null ||
                anchors.Anchors == null
                    ? new List<QuestionAnchor>()
                    : anchors.Anchors
                        .Where(item => item != null)
                        .ToList();
            var primary = all
                .Where(item =>
                    item.Level == QuestionAnchorLevel.Primary)
                .ToList();
            var secondaryCount = all.Count - primary.Count;
            var trustedCount = all.Count(item =>
                item.Source != QuestionAnchorSource.LayoutFallback &&
                item.Confidence >= 0.75);
            var ocrCount = all.Count(item =>
                (item.Source == QuestionAnchorSource.Ocr ||
                 item.Source == QuestionAnchorSource.Merged) &&
                item.Confidence >= 0.83);
            var averageConfidence = all.Count == 0
                ? 0
                : all.Average(item => item.Confidence);
            var sequenceQuality = EstimateSequenceQuality(primary);
            var verticalCoverage = EstimateVerticalCoverage(primary);
            var layoutRegions = layout == null ||
                layout.Regions == null
                    ? new List<NormalizedRectangle>()
                    : layout.Regions;
            var layoutEvidence = layout == null
                ? 0
                : layout.Confidence *
                  Math.Min(1.0, layoutRegions.Count / 4.0);
            var largeRegionPenalty =
                layoutRegions.Count == 1 &&
                layoutRegions[0].Width *
                layoutRegions[0].Height >= 0.60 &&
                all.Count < 3
                    ? 0.12
                    : 0;
            var score = Clamp01(
                0.24 * Math.Min(primary.Count / 4.0, 1.0) +
                0.20 * Math.Min(all.Count / 6.0, 1.0) +
                0.18 * Math.Min(trustedCount / 3.0, 1.0) +
                0.14 * sequenceQuality +
                0.08 * verticalCoverage +
                0.10 * averageConfidence +
                0.06 * layoutEvidence -
                largeRegionPenalty);
            var eligible =
                primary.Count > 0 &&
                (primary.Count >= 2 ||
                 (primary.Count >= 1 && secondaryCount >= 2)) &&
                trustedCount >= 2 &&
                !(layoutRegions.Count == 1 && all.Count < 3);

            return new ReferenceOrientationCandidate
            {
                AppliedRotationDegrees = rotation,
                AnchorCount = all.Count,
                PrimaryAnchorCount = primary.Count,
                SecondaryAnchorCount = secondaryCount,
                TrustedAnchorCount = trustedCount,
                OcrAnchorCount = ocrCount,
                SequenceQuality = sequenceQuality,
                VerticalCoverage = verticalCoverage,
                AverageConfidence = averageConfidence,
                Score = score,
                IsEligible = eligible,
                AnchorDetection = anchors,
                LayoutDetection = layout
            };
        }

        private static ReferenceOrientationResult SelectWinner(
            IList<ReferenceOrientationCandidate> candidates,
            bool allowDeclaredUprightFallback)
        {
            var ordered = candidates
                .OrderByDescending(item => item.Score)
                .ThenByDescending(item => item.TrustedAnchorCount)
                .ThenBy(item => item.AppliedRotationDegrees)
                .ToList();
            var best = ordered.Count > 0 ? ordered[0] : null;
            var runner = ordered.Count > 1 ? ordered[1] : null;
            var margin = best == null
                ? 0
                : best.Score - (runner == null ? 0 : runner.Score);
            var hasOcrEvidence =
                best != null && best.OcrAnchorCount >= 2;
            var accepted = false;
            if (best != null && best.IsEligible)
            {
                if (hasOcrEvidence)
                {
                    accepted =
                        (best.Score >= 0.62 && margin >= 0.12) ||
                        (best.Score >= 0.50 &&
                         margin >= 0.20 &&
                         best.TrustedAnchorCount >= 3 &&
                         best.AnchorCount >= 3);
                }
                else
                {
                    accepted =
                        best.PrimaryAnchorCount >= 3 &&
                        best.TrustedAnchorCount >= 3 &&
                        best.Score >= 0.70 &&
                        margin >= 0.15;
                }
            }

            var confidence = best == null
                ? 0
                : Clamp01(
                    0.65 * best.Score +
                    0.35 * Math.Min(1.0, margin / 0.25));
            if (!hasOcrEvidence)
            {
                confidence = Math.Min(0.82, confidence);
            }
            var usedDeclaredUprightFallback = false;
            if (!accepted && allowDeclaredUprightFallback)
            {
                var upright = candidates.FirstOrDefault(item =>
                    item.AppliedRotationDegrees == 0);
                var layout = upright == null
                    ? null
                    : upright.LayoutDetection;
                var layoutRegions = layout == null ||
                    layout.Regions == null
                        ? new List<NormalizedRectangle>()
                        : layout.Regions;
                var largestRegionArea = layoutRegions.Count == 0
                    ? 1.0
                    : layoutRegions.Max(item =>
                        item.Width * item.Height);
                if (upright != null &&
                    upright.OcrAnchorCount == 0 &&
                    layout != null &&
                    layout.Confidence >= 0.62 &&
                    layoutRegions.Count >= 2 &&
                    largestRegionArea < 0.78)
                {
                    best = upright;
                    runner = ordered
                        .Where(item => !Object.ReferenceEquals(
                            item,
                            upright))
                        .FirstOrDefault();
                    margin = Math.Max(
                        0,
                        upright.Score -
                            (runner == null
                                ? 0
                                : runner.Score));
                    confidence = Math.Min(
                        0.62,
                        0.32 +
                        layout.Confidence * 0.38);
                    accepted = true;
                    usedDeclaredUprightFallback = true;
                }
            }

            return new ReferenceOrientationResult
            {
                IsAccepted = accepted,
                UsedDeclaredUprightFallback =
                    usedDeclaredUprightFallback,
                Best = best,
                RunnerUp = runner,
                Margin = margin,
                OrientationConfidence = confidence,
                Candidates = ordered,
                Message = BuildMessage(
                    accepted,
                    best,
                    runner,
                    confidence,
                    margin,
                    usedDeclaredUprightFallback)
            };
        }

        private static string BuildMessage(
            bool accepted,
            ReferenceOrientationCandidate best,
            ReferenceOrientationCandidate runner,
            double confidence,
            double margin,
            bool usedDeclaredUprightFallback)
        {
            if (best == null)
            {
                return "没有得到可用的页面方向候选。";
            }
            if (!accepted)
            {
                return string.Format(
                    "无法可靠判断卷头方向（最佳 {0}°：{1:0}%，次选 {2}°：{3:0}%，分差 {4:0}%）。" +
                    "请将练习竖版、卷头朝上重新拍摄；软件不会生成猜测题框。",
                    best.AppliedRotationDegrees,
                    best.Score * 100.0,
                    runner == null
                        ? 0
                        : runner.AppliedRotationDegrees,
                    runner == null
                        ? 0
                        : runner.Score * 100.0,
                    margin * 100.0);
            }
            if (usedDeclaredUprightFallback)
            {
                return string.Format(
                    "未取得可靠的文字方向证据；已按“竖版、卷头朝上”规则使用当前方向，" +
                    "方向置信度 {0:0}%。请先检查题框；如文字识别长期不可用，" +
                    "请在 Windows 中安装中文 OCR 语言功能。",
                    confidence * 100.0);
            }
            if (best.AppliedRotationDegrees == 0)
            {
                return string.Format(
                    "卷头方向正确，方向置信度 {0:0}%。",
                    confidence * 100.0);
            }
            return string.Format(
                "检测到页面横倒或倒置，已自动旋转 {0}°；方向置信度 {1:0}%。",
                best.AppliedRotationDegrees,
                confidence * 100.0);
        }

        private static double EstimateSequenceQuality(
            IList<QuestionAnchor> primary)
        {
            var values = primary
                .Where(item =>
                    (item.Source == QuestionAnchorSource.Ocr ||
                     item.Source == QuestionAnchorSource.Merged) &&
                    item.Confidence >= 0.88)
                .OrderBy(item => item.AnchorBounds.Y)
                .Select(item =>
                {
                    int value;
                    return TryParseNumber(item.LocalLabel, out value)
                        ? (int?)value
                        : null;
                })
                .Where(item => item.HasValue)
                .Select(item => item.Value)
                .ToList();
            if (values.Count < 2)
            {
                return 0;
            }
            var matching = 0;
            for (var index = 1; index < values.Count; index++)
            {
                if (values[index] == values[index - 1] + 1)
                {
                    matching++;
                }
            }
            return matching / (double)(values.Count - 1);
        }

        private static double EstimateVerticalCoverage(
            IList<QuestionAnchor> primary)
        {
            if (primary.Count < 2)
            {
                return 0;
            }
            var centers = primary
                .Select(item =>
                    item.AnchorBounds.Y +
                    item.AnchorBounds.Height * 0.5)
                .ToList();
            return Math.Min(
                1.0,
                (centers.Max() - centers.Min()) / 0.45);
        }

        private static bool TryParseNumber(
            string text,
            out int value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }
            var compact = text.Trim();
            if (int.TryParse(compact, out value))
            {
                return value > 0;
            }

            var total = 0;
            var pending = 0;
            foreach (var character in compact)
            {
                var digit = ChineseDigit(character);
                if (digit >= 0)
                {
                    pending = digit;
                }
                else if (character == '十')
                {
                    total += (pending == 0 ? 1 : pending) * 10;
                    pending = 0;
                }
                else if (character == '百')
                {
                    total += (pending == 0 ? 1 : pending) * 100;
                    pending = 0;
                }
                else
                {
                    return false;
                }
            }
            total += pending;
            value = total;
            return value > 0;
        }

        private static int ChineseDigit(char character)
        {
            switch (character)
            {
                case '一': return 1;
                case '二': return 2;
                case '三': return 3;
                case '四': return 4;
                case '五': return 5;
                case '六': return 6;
                case '七': return 7;
                case '八': return 8;
                case '九': return 9;
                default: return -1;
            }
        }

        private static Bitmap CreateProbeBitmap(Bitmap source)
        {
            var scale = Math.Min(
                1.0,
                ProbeLongEdge /
                (double)Math.Max(source.Width, source.Height));
            if (scale >= 0.999)
            {
                return new Bitmap(source);
            }
            var width = Math.Max(
                1,
                (int)Math.Round(source.Width * scale));
            var height = Math.Max(
                1,
                (int)Math.Round(source.Height * scale));
            var probe = new Bitmap(
                width,
                height,
                PixelFormat.Format24bppRgb);
            using (var graphics = Graphics.FromImage(probe))
            {
                graphics.Clear(Color.White);
                graphics.InterpolationMode =
                    InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode =
                    PixelOffsetMode.HighQuality;
                graphics.DrawImage(
                    source,
                    new Rectangle(0, 0, width, height));
            }
            return probe;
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

        private static int NormalizeRotation(int rotation)
        {
            var normalized = rotation % 360;
            if (normalized < 0)
            {
                normalized += 360;
            }
            return normalized;
        }

        private static double Clamp01(double value)
        {
            return Math.Max(0, Math.Min(1, value));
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
                // A temporary candidate cleanup must not hide a result.
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch
            {
                // One-click local cleanup can remove any rare leftover.
            }
        }
    }
}
