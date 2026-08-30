using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace ExerciseMarkAnalyzer.Core
{
    public sealed class PageQualityInspection
    {
        public string Path { get; internal set; }

        public int Width { get; internal set; }

        public int Height { get; internal set; }

        public bool IsPortrait { get; internal set; }

        public bool MeetsMinimumResolution { get; internal set; }

        public bool MeetsRecommendedResolution { get; internal set; }

        public bool IsClearlyReadable { get; internal set; }

        public double ContrastScore { get; internal set; }

        public double SharpnessScore { get; internal set; }

        public double StrongEdgeRatio { get; internal set; }

        public string BlockingReason { get; internal set; }

        public string Warning { get; internal set; }

        public bool IsAccepted
        {
            get
            {
                return IsPortrait &&
                    MeetsMinimumResolution &&
                    IsClearlyReadable;
            }
        }
    }

    /// <summary>
    /// Performs a fast local preflight before a page is accepted into a
    /// batch. The product intentionally accepts portrait pages only. Mild
    /// skew and perspective are handled later by PageAligner.
    /// </summary>
    public static class PageQualityInspector
    {
        public const int MinimumPortraitWidth = 480;
        public const int MinimumPortraitHeight = 800;
        public const int RecommendedPortraitWidth = 1200;
        public const int RecommendedPortraitHeight = 1800;

        private const int AnalysisLongEdge = 900;
        private const double MinimumContrast = 10.0;
        private const double MinimumSharpness = 1.35;
        private const double MinimumStrongEdgeRatio = 0.0045;

        public static PageQualityInspection Inspect(ImportedPage page)
        {
            if (page == null)
            {
                throw new ArgumentNullException("page");
            }
            return Inspect(
                page.ImagePath,
                page.PixelWidth,
                page.PixelHeight);
        }

        public static PageQualityInspection Inspect(
            string imagePath,
            int knownWidth,
            int knownHeight)
        {
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                throw new ArgumentException("图像路径不能为空。", "imagePath");
            }
            var fullPath = System.IO.Path.GetFullPath(imagePath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException(
                    "找不到需要检查的练习页面。",
                    fullPath);
            }

            using (var source = LoadBitmapUnlocked(fullPath))
            {
                var width = knownWidth > 0 ? knownWidth : source.Width;
                var height = knownHeight > 0 ? knownHeight : source.Height;
                var inspection = new PageQualityInspection
                {
                    Path = fullPath,
                    Width = width,
                    Height = height,
                    IsPortrait = height > width,
                    MeetsMinimumResolution =
                        width >= MinimumPortraitWidth &&
                        height >= MinimumPortraitHeight,
                    MeetsRecommendedResolution =
                        width >= RecommendedPortraitWidth &&
                        height >= RecommendedPortraitHeight
                };

                MeasureReadability(source, inspection);
                inspection.IsClearlyReadable =
                    inspection.ContrastScore >= MinimumContrast &&
                    inspection.SharpnessScore >= MinimumSharpness &&
                    inspection.StrongEdgeRatio >= MinimumStrongEdgeRatio;

                if (!inspection.IsPortrait)
                {
                    inspection.BlockingReason =
                        "不是竖版整页照片";
                }
                else if (!inspection.MeetsMinimumResolution)
                {
                    inspection.BlockingReason = string.Format(
                        "分辨率过低（{0}×{1}，最低 {2}×{3}）",
                        width,
                        height,
                        MinimumPortraitWidth,
                        MinimumPortraitHeight);
                }
                else if (!inspection.IsClearlyReadable)
                {
                    inspection.BlockingReason =
                        "页面明显模糊、过淡或文字边缘不清";
                }
                else if (!inspection.MeetsRecommendedResolution)
                {
                    inspection.Warning = string.Format(
                        "分辨率 {0}×{1}；A3 或密集试卷建议至少 {2}×{3}",
                        width,
                        height,
                        RecommendedPortraitWidth,
                        RecommendedPortraitHeight);
                }
                return inspection;
            }
        }

        private static void MeasureReadability(
            Bitmap source,
            PageQualityInspection inspection)
        {
            var scale = Math.Min(
                1.0,
                AnalysisLongEdge /
                    (double)Math.Max(source.Width, source.Height));
            var width = Math.Max(
                24,
                (int)Math.Round(source.Width * scale));
            var height = Math.Max(
                24,
                (int)Math.Round(source.Height * scale));

            using (var sample = new Bitmap(
                width,
                height,
                PixelFormat.Format24bppRgb))
            {
                using (var graphics = Graphics.FromImage(sample))
                {
                    graphics.Clear(Color.White);
                    graphics.CompositingMode =
                        CompositingMode.SourceCopy;
                    graphics.InterpolationMode =
                        InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode =
                        PixelOffsetMode.HighQuality;
                    graphics.DrawImage(
                        source,
                        new Rectangle(0, 0, width, height));
                }

                var values = ReadGrayscale(sample);
                var count = values.Length;
                double sum = 0;
                double sumSquares = 0;
                for (var index = 0; index < count; index++)
                {
                    var value = values[index];
                    sum += value;
                    sumSquares += value * value;
                }
                var mean = sum / Math.Max(1, count);
                inspection.ContrastScore = Math.Sqrt(
                    Math.Max(
                        0,
                        sumSquares / Math.Max(1, count) -
                        mean * mean));

                double laplacianSum = 0;
                var strongEdges = 0;
                var interior = 0;
                for (var y = 1; y < height - 1; y++)
                {
                    var row = y * width;
                    for (var x = 1; x < width - 1; x++)
                    {
                        var index = row + x;
                        var laplacian = Math.Abs(
                            values[index] * 4 -
                            values[index - 1] -
                            values[index + 1] -
                            values[index - width] -
                            values[index + width]);
                        laplacianSum += laplacian;
                        if (laplacian >= 24)
                        {
                            strongEdges++;
                        }
                        interior++;
                    }
                }
                inspection.SharpnessScore =
                    laplacianSum / Math.Max(1, interior);
                inspection.StrongEdgeRatio =
                    strongEdges / (double)Math.Max(1, interior);
            }
        }

        private static byte[] ReadGrayscale(Bitmap bitmap)
        {
            var rectangle = new Rectangle(
                0,
                0,
                bitmap.Width,
                bitmap.Height);
            var data = bitmap.LockBits(
                rectangle,
                ImageLockMode.ReadOnly,
                PixelFormat.Format24bppRgb);
            try
            {
                var result = new byte[
                    checked(bitmap.Width * bitmap.Height)];
                var stride = Math.Abs(data.Stride);
                var source = new byte[
                    checked(stride * bitmap.Height)];
                Marshal.Copy(data.Scan0, source, 0, source.Length);
                for (var y = 0; y < bitmap.Height; y++)
                {
                    var sourceRow = data.Stride >= 0
                        ? y * stride
                        : (bitmap.Height - 1 - y) * stride;
                    var targetRow = y * bitmap.Width;
                    for (var x = 0; x < bitmap.Width; x++)
                    {
                        var pixel = sourceRow + x * 3;
                        result[targetRow + x] = (byte)(
                            (source[pixel + 2] * 77 +
                             source[pixel + 1] * 150 +
                             source[pixel] * 29) >> 8);
                    }
                }
                return result;
            }
            finally
            {
                bitmap.UnlockBits(data);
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
    }
}
