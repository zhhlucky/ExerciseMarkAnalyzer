using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;

namespace ExerciseMarkAnalyzer.Core
{
    /// <summary>
    /// A sub-pixel point in source-image coordinates.  This deliberately does
    /// not depend on WPF's Point type so that the recognition core can run in a
    /// worker process or unit test without loading PresentationCore.
    /// </summary>
    public sealed class ImagePoint
    {
        public ImagePoint()
        {
        }

        public ImagePoint(double x, double y)
        {
            X = x;
            Y = y;
        }

        public double X { get; set; }
        public double Y { get; set; }

        internal ImagePoint Copy()
        {
            return new ImagePoint(X, Y);
        }
    }

    public sealed class PageDetectionResult
    {
        public PageDetectionResult()
        {
            Corners = new List<ImagePoint>();
            Message = String.Empty;
        }

        /// <summary>Top-left, top-right, bottom-right and bottom-left.</summary>
        public IList<ImagePoint> Corners { get; internal set; }
        public double Confidence { get; internal set; }
        public bool UsedFullFrameFallback { get; internal set; }
        public string Message { get; internal set; }
    }

    public sealed class PageAlignmentResult : IDisposable
    {
        public PageAlignmentResult()
        {
            Corners = new List<ImagePoint>();
            Homography = new List<double>();
            Message = String.Empty;
        }

        /// <summary>
        /// The caller owns this bitmap. Dispose the result, or the bitmap,
        /// when the page preview and classification work are complete.
        /// </summary>
        public Bitmap Image { get; internal set; }
        public bool IsSuccessful { get; internal set; }
        public double Confidence { get; internal set; }
        public int OrientationDegrees { get; internal set; }
        public int RotationDegrees { get { return OrientationDegrees; } }
        public double TranslationX { get; internal set; }
        public double TranslationY { get; internal set; }
        public IList<ImagePoint> Corners { get; internal set; }
        public IList<double> Homography { get; internal set; }
        public string Message { get; internal set; }

        public void Dispose()
        {
            if (Image != null)
            {
                Image.Dispose();
                Image = null;
            }
        }
    }

    /// <summary>
    /// Finds the largest light, low-chroma page component.  The detector is
    /// intentionally conservative: a scan which already fills the frame is a
    /// valid page and falls back to the image rectangle.
    /// </summary>
    public static class PageDetector
    {
        public static PageDetectionResult DetectCorners(Bitmap source)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }
            using (PixelBuffer buffer = PixelBuffer.FromBitmap(source))
            {
                return DetectCorners(buffer);
            }
        }

        internal static PageDetectionResult DetectCorners(PixelBuffer source)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }
            if (source.Width < 8 || source.Height < 8)
            {
                return CreateFrameResult(source.Width, source.Height, 0.20,
                    "图像尺寸过小，已使用完整画面。");
            }

            using (PixelBuffer sample = source.CreateThumbnail(640, 640))
            {
                int width = sample.Width;
                int height = sample.Height;
                int count = width * height;
                byte[] gray = sample.CreateGray();
                int otsu = ImageMath.OtsuThreshold(gray);
                int lightThreshold = ImageMath.ClampInt(otsu + 8, 132, 236);
                bool[] candidate = new bool[count];
                int lightCount = 0;

                for (int i = 0; i < count; i++)
                {
                    int p = i * 3;
                    int b = sample.Data[p];
                    int g = sample.Data[p + 1];
                    int r = sample.Data[p + 2];
                    int maximum = Math.Max(r, Math.Max(g, b));
                    int minimum = Math.Min(r, Math.Min(g, b));
                    bool isPaper = gray[i] >= lightThreshold &&
                                   maximum - minimum <= 82;
                    candidate[i] = isPaper;
                    if (isPaper)
                    {
                        lightCount++;
                    }
                }

                double lightRatio = lightCount / (double)count;
                if (lightRatio > 0.93)
                {
                    return CreateFrameResult(source.Width, source.Height, 0.88,
                        "页面已基本填满画面。");
                }

                candidate = ImageMath.CloseMask(candidate, width, height, 2);
                ComponentBounds component = FindLargestComponent(candidate, width, height);
                if (component == null ||
                    component.PixelCount < count * 0.16)
                {
                    return CreateFrameResult(source.Width, source.Height, 0.34,
                        "未找到稳定的页面边界，已使用完整画面。");
                }

                ImagePoint[] smallCorners = FindExtremaCorners(
                    candidate, width, height, component.Label);
                if (!AreCornersUsable(smallCorners, width, height))
                {
                    return CreateFrameResult(source.Width, source.Height, 0.32,
                        "页面角点不完整，已使用完整画面。");
                }

                double scaleX = (source.Width - 1.0) / Math.Max(1.0, width - 1.0);
                double scaleY = (source.Height - 1.0) / Math.Max(1.0, height - 1.0);
                var corners = new List<ImagePoint>(4);
                for (int i = 0; i < 4; i++)
                {
                    corners.Add(new ImagePoint(
                        smallCorners[i].X * scaleX,
                        smallCorners[i].Y * scaleY));
                }

                double areaRatio = Math.Abs(ImageMath.PolygonArea(smallCorners)) /
                                   Math.Max(1.0, (width - 1.0) * (height - 1.0));
                double rectangularity = ImageMath.QuadrilateralQuality(smallCorners);
                double confidence = ImageMath.Clamp(
                    0.20 + areaRatio * 0.52 + rectangularity * 0.28, 0.0, 0.98);
                return new PageDetectionResult
                {
                    Corners = corners,
                    Confidence = confidence,
                    UsedFullFrameFallback = false,
                    Message = confidence < 0.55
                        ? "页面边界置信度较低，建议在预览中复核。"
                        : "已检测页面四角。"
                };
            }
        }

        private static PageDetectionResult CreateFrameResult(
            int width, int height, double confidence, string message)
        {
            int right = Math.Max(0, width - 1);
            int bottom = Math.Max(0, height - 1);
            return new PageDetectionResult
            {
                Corners = new List<ImagePoint>
                {
                    new ImagePoint(0, 0),
                    new ImagePoint(right, 0),
                    new ImagePoint(right, bottom),
                    new ImagePoint(0, bottom)
                },
                Confidence = confidence,
                UsedFullFrameFallback = true,
                Message = message
            };
        }

        private static ComponentBounds FindLargestComponent(
            bool[] mask, int width, int height)
        {
            int count = width * height;
            int[] labels = new int[count];
            int[] queue = new int[count];
            int nextLabel = 0;
            ComponentBounds best = null;

            for (int start = 0; start < count; start++)
            {
                if (!mask[start] || labels[start] != 0)
                {
                    continue;
                }

                nextLabel++;
                int head = 0;
                int tail = 0;
                queue[tail++] = start;
                labels[start] = nextLabel;
                var current = new ComponentBounds(nextLabel, width, height);

                while (head < tail)
                {
                    int index = queue[head++];
                    int y = index / width;
                    int x = index - y * width;
                    current.Include(x, y);

                    if (x > 0)
                    {
                        AddPageNeighbour(index - 1, nextLabel, mask, labels, queue, ref tail);
                    }
                    if (x + 1 < width)
                    {
                        AddPageNeighbour(index + 1, nextLabel, mask, labels, queue, ref tail);
                    }
                    if (y > 0)
                    {
                        AddPageNeighbour(index - width, nextLabel, mask, labels, queue, ref tail);
                    }
                    if (y + 1 < height)
                    {
                        AddPageNeighbour(index + width, nextLabel, mask, labels, queue, ref tail);
                    }
                }

                bool nearCenter =
                    current.Left <= width * 0.55 && current.Right >= width * 0.45 &&
                    current.Top <= height * 0.55 && current.Bottom >= height * 0.45;
                double score = current.PixelCount * (nearCenter ? 1.25 : 1.0);
                if (best == null || score > best.Score)
                {
                    current.Score = score;
                    best = current;
                }
            }

            if (best != null)
            {
                // Re-label only the selected component in the supplied mask.
                for (int i = 0; i < count; i++)
                {
                    mask[i] = labels[i] == best.Label;
                }
            }
            return best;
        }

        private static void AddPageNeighbour(
            int index,
            int label,
            bool[] mask,
            int[] labels,
            int[] queue,
            ref int tail)
        {
            if (mask[index] && labels[index] == 0)
            {
                labels[index] = label;
                queue[tail++] = index;
            }
        }

        private static ImagePoint[] FindExtremaCorners(
            bool[] selectedComponent, int width, int height, int unusedLabel)
        {
            double minSum = Double.MaxValue;
            double maxSum = Double.MinValue;
            double minDifference = Double.MaxValue;
            double maxDifference = Double.MinValue;
            var topLeft = new ImagePoint();
            var topRight = new ImagePoint();
            var bottomRight = new ImagePoint();
            var bottomLeft = new ImagePoint();

            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (!selectedComponent[row + x])
                    {
                        continue;
                    }
                    double sum = x + y;
                    double difference = x - y;
                    if (sum < minSum)
                    {
                        minSum = sum;
                        topLeft.X = x;
                        topLeft.Y = y;
                    }
                    if (difference > maxDifference)
                    {
                        maxDifference = difference;
                        topRight.X = x;
                        topRight.Y = y;
                    }
                    if (sum > maxSum)
                    {
                        maxSum = sum;
                        bottomRight.X = x;
                        bottomRight.Y = y;
                    }
                    if (difference < minDifference)
                    {
                        minDifference = difference;
                        bottomLeft.X = x;
                        bottomLeft.Y = y;
                    }
                }
            }

            return new[] { topLeft, topRight, bottomRight, bottomLeft };
        }

        private static bool AreCornersUsable(
            ImagePoint[] corners, int width, int height)
        {
            if (corners == null || corners.Length != 4)
            {
                return false;
            }
            double area = Math.Abs(ImageMath.PolygonArea(corners));
            if (area < width * height * 0.12)
            {
                return false;
            }
            double minimumSide = Math.Min(width, height) * 0.16;
            for (int i = 0; i < 4; i++)
            {
                ImagePoint a = corners[i];
                ImagePoint b = corners[(i + 1) % 4];
                double dx = a.X - b.X;
                double dy = a.Y - b.Y;
                if (Math.Sqrt(dx * dx + dy * dy) < minimumSide)
                {
                    return false;
                }
            }
            return true;
        }
    }

    /// <summary>
    /// Perspective-corrects a photographed sheet to the template size, tries
    /// the four right-angle orientations, then performs a small translation
    /// search against printed edges in the template.
    /// </summary>
    public static class PageAligner
    {
        /// <summary>
        /// Creates a copy of a shared template safely when callers process
        /// several student pages in parallel.
        /// </summary>
        public static Bitmap CreateThreadSafeCopy(Bitmap sharedTemplate)
        {
            if (sharedTemplate == null)
            {
                throw new ArgumentNullException("sharedTemplate");
            }
            // GDI+ Image instances are not safe for concurrent reads. Lock the
            // image instance (rather than a global gate) so unrelated
            // templates can still be snapshotted in parallel.
            lock (sharedTemplate)
            {
                return new Bitmap(sharedTemplate);
            }
        }

        public static PageAlignmentResult Align(Bitmap source, Bitmap template)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }
            if (template == null)
            {
                throw new ArgumentNullException("template");
            }

            int templateWidth;
            int templateHeight;
            PixelBuffer templateBuffer;
            // Only the short GDI+ snapshot is serialized. Corner detection,
            // warping and classification run against private byte buffers and
            // remain fully parallel.
            lock (template)
            {
                templateWidth = template.Width;
                templateHeight = template.Height;
                if (templateWidth < 8 || templateHeight < 8)
                {
                    throw new ArgumentException("模板图像尺寸过小。", "template");
                }
                templateBuffer = PixelBuffer.FromBitmap(template);
            }

            using (templateBuffer)
            using (PixelBuffer sourceBuffer = PixelBuffer.FromBitmap(source))
            {
                PageDetectionResult page = PageDetector.DetectCorners(sourceBuffer);
                int scoreWidth = Math.Min(220, templateWidth);
                int scoreHeight = (int)Math.Round(
                    scoreWidth * templateHeight / (double)templateWidth);
                if (scoreHeight > 300)
                {
                    scoreHeight = 300;
                    scoreWidth = Math.Max(24, (int)Math.Round(
                        scoreHeight * templateWidth / (double)templateHeight));
                }
                scoreWidth = Math.Max(24, scoreWidth);
                scoreHeight = Math.Max(24, scoreHeight);

                GrayImage templateSmall = templateBuffer.CreateGrayThumbnail(
                    scoreWidth, scoreHeight);
                GrayImage templateEdges = templateSmall.CreateEdgeMap();
                AlignmentCandidate best = null;

                ImagePoint[] detected = CopyCorners(page.Corners);
                for (int turn = 0; turn < 4; turn++)
                {
                    ImagePoint[] oriented = RotateCornerOrder(detected, turn);
                    double[] homography = Homography.CreateDestinationToSource(
                        oriented, templateWidth, templateHeight);
                    if (homography == null)
                    {
                        continue;
                    }

                    GrayImage candidateImage = WarpGrayForScore(
                        sourceBuffer, homography, templateWidth, templateHeight,
                        scoreWidth, scoreHeight);
                    GrayImage candidateEdges = candidateImage.CreateEdgeMap();
                    AlignmentCandidate candidate = SearchTranslation(
                        templateSmall, templateEdges, candidateImage, candidateEdges);
                    candidate.Homography = homography;
                    candidate.OrientationDegrees = turn * 90;

                    if (best == null || candidate.Score > best.Score)
                    {
                        best = candidate;
                    }
                }

                if (best == null)
                {
                    Bitmap fallback = new Bitmap(
                        templateWidth, templateHeight, PixelFormat.Format24bppRgb);
                    using (Graphics graphics = Graphics.FromImage(fallback))
                    {
                        graphics.Clear(Color.White);
                        graphics.DrawImage(source, new Rectangle(
                            0, 0, fallback.Width, fallback.Height));
                    }
                    return new PageAlignmentResult
                    {
                        Image = fallback,
                        IsSuccessful = false,
                        Confidence = 0.10,
                        OrientationDegrees = 0,
                        TranslationX = 0,
                        TranslationY = 0,
                        Corners = page.Corners,
                        Message = "无法求得透视变换，已按模板尺寸缩放；请人工复核。"
                    };
                }

                double shiftX = best.OffsetX *
                    (templateWidth - 1.0) / Math.Max(1.0, scoreWidth - 1.0);
                double shiftY = best.OffsetY *
                    (templateHeight - 1.0) / Math.Max(1.0, scoreHeight - 1.0);
                Bitmap aligned = WarpColor(
                    sourceBuffer, best.Homography,
                    templateWidth, templateHeight, shiftX, shiftY);

                double confidence = ImageMath.Clamp(
                    (0.25 + best.Score * 0.75) *
                    (0.72 + page.Confidence * 0.28), 0.0, 0.99);
                string message;
                if (confidence < 0.52)
                {
                    message = "页面已校正，但与模板匹配度较低，建议人工复核。";
                }
                else if (page.UsedFullFrameFallback)
                {
                    message = "按完整画面完成透视与模板精对齐。";
                }
                else
                {
                    message = "已完成四角、透视、方向和模板精对齐。";
                }

                return new PageAlignmentResult
                {
                    Image = aligned,
                    IsSuccessful = confidence >= 0.35,
                    Confidence = confidence,
                    OrientationDegrees = best.OrientationDegrees,
                    TranslationX = shiftX,
                    TranslationY = shiftY,
                    Corners = page.Corners,
                    Homography = new List<double>(best.Homography),
                    Message = message
                };
            }
        }

        public static Bitmap WarpPerspective(
            Bitmap source,
            IList<ImagePoint> sourceCorners,
            int destinationWidth,
            int destinationHeight)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }
            if (sourceCorners == null || sourceCorners.Count != 4)
            {
                throw new ArgumentException("必须提供左上、右上、右下、左下四个角点。",
                    "sourceCorners");
            }
            if (destinationWidth < 1 || destinationHeight < 1)
            {
                throw new ArgumentOutOfRangeException("destinationWidth");
            }

            ImagePoint[] corners = CopyCorners(sourceCorners);
            double[] homography = Homography.CreateDestinationToSource(
                corners, destinationWidth, destinationHeight);
            if (homography == null)
            {
                throw new ArgumentException("四个角点不能构成有效页面。", "sourceCorners");
            }
            using (PixelBuffer buffer = PixelBuffer.FromBitmap(source))
            {
                return WarpColor(buffer, homography,
                    destinationWidth, destinationHeight, 0, 0);
            }
        }

        private static ImagePoint[] CopyCorners(IList<ImagePoint> corners)
        {
            if (corners == null || corners.Count != 4)
            {
                throw new ArgumentException("需要四个页面角点。", "corners");
            }
            return new[]
            {
                corners[0].Copy(),
                corners[1].Copy(),
                corners[2].Copy(),
                corners[3].Copy()
            };
        }

        private static ImagePoint[] RotateCornerOrder(ImagePoint[] corners, int turn)
        {
            int[] order;
            switch (turn & 3)
            {
                case 1:
                    order = new[] { 3, 0, 1, 2 };
                    break;
                case 2:
                    order = new[] { 2, 3, 0, 1 };
                    break;
                case 3:
                    order = new[] { 1, 2, 3, 0 };
                    break;
                default:
                    order = new[] { 0, 1, 2, 3 };
                    break;
            }
            return new[]
            {
                corners[order[0]].Copy(),
                corners[order[1]].Copy(),
                corners[order[2]].Copy(),
                corners[order[3]].Copy()
            };
        }

        private static GrayImage WarpGrayForScore(
            PixelBuffer source,
            double[] homography,
            int destinationWidth,
            int destinationHeight,
            int scoreWidth,
            int scoreHeight)
        {
            var output = new GrayImage(scoreWidth, scoreHeight);
            double scaleX = (destinationWidth - 1.0) / Math.Max(1.0, scoreWidth - 1.0);
            double scaleY = (destinationHeight - 1.0) / Math.Max(1.0, scoreHeight - 1.0);
            for (int y = 0; y < scoreHeight; y++)
            {
                double destinationY = y * scaleY;
                int row = y * scoreWidth;
                for (int x = 0; x < scoreWidth; x++)
                {
                    double sourceX;
                    double sourceY;
                    Homography.Transform(
                        homography, x * scaleX, destinationY,
                        out sourceX, out sourceY);
                    output.Data[row + x] = source.SampleGray(sourceX, sourceY);
                }
            }
            return output;
        }

        private static AlignmentCandidate SearchTranslation(
            GrayImage template,
            GrayImage templateEdges,
            GrayImage candidate,
            GrayImage candidateEdges)
        {
            int bestX = 0;
            int bestY = 0;
            double bestScore = Double.MinValue;

            for (int y = -6; y <= 6; y += 2)
            {
                for (int x = -6; x <= 6; x += 2)
                {
                    double score = AlignmentScore(
                        template, templateEdges, candidate, candidateEdges, x, y);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestX = x;
                        bestY = y;
                    }
                }
            }

            int coarseX = bestX;
            int coarseY = bestY;
            for (int y = coarseY - 2; y <= coarseY + 2; y++)
            {
                for (int x = coarseX - 2; x <= coarseX + 2; x++)
                {
                    double score = AlignmentScore(
                        template, templateEdges, candidate, candidateEdges, x, y);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestX = x;
                        bestY = y;
                    }
                }
            }

            return new AlignmentCandidate
            {
                OffsetX = bestX,
                OffsetY = bestY,
                Score = ImageMath.Clamp(bestScore, 0.0, 1.0)
            };
        }

        private static double AlignmentScore(
            GrayImage template,
            GrayImage templateEdges,
            GrayImage candidate,
            GrayImage candidateEdges,
            int offsetX,
            int offsetY)
        {
            int width = template.Width;
            int height = template.Height;
            int marginX = Math.Max(2, width / 30);
            int marginY = Math.Max(2, height / 30);
            double edgeIntersection = 0;
            double edgeUnion = 0;
            double grayDifference = 0;
            int samples = 0;

            for (int y = marginY; y < height - marginY; y++)
            {
                int candidateY = y + offsetY;
                if (candidateY < 1 || candidateY >= height - 1)
                {
                    continue;
                }
                int templateRow = y * width;
                int candidateRow = candidateY * width;
                for (int x = marginX; x < width - marginX; x++)
                {
                    int candidateX = x + offsetX;
                    if (candidateX < 1 || candidateX >= width - 1)
                    {
                        continue;
                    }
                    int a = templateEdges.Data[templateRow + x];
                    int b = candidateEdges.Data[candidateRow + candidateX];
                    edgeIntersection += Math.Min(a, b);
                    edgeUnion += Math.Max(a, b);
                    grayDifference += Math.Abs(
                        template.Data[templateRow + x] -
                        candidate.Data[candidateRow + candidateX]);
                    samples++;
                }
            }

            if (samples == 0)
            {
                return 0;
            }
            double edgeScore = edgeUnion < 1
                ? 0.5
                : edgeIntersection / edgeUnion;
            double grayScore = 1.0 - grayDifference / (samples * 255.0);
            return ImageMath.Clamp(edgeScore * 0.82 + grayScore * 0.18, 0.0, 1.0);
        }

        private static Bitmap WarpColor(
            PixelBuffer source,
            double[] homography,
            int width,
            int height,
            double shiftX,
            double shiftY)
        {
            var output = new PixelBuffer(width, height);
            for (int y = 0; y < height; y++)
            {
                int row = y * width * 3;
                for (int x = 0; x < width; x++)
                {
                    double sourceX;
                    double sourceY;
                    Homography.Transform(
                        homography, x + shiftX, y + shiftY,
                        out sourceX, out sourceY);
                    int outputIndex = row + x * 3;
                    source.SampleBgr(sourceX, sourceY, output.Data, outputIndex);
                }
            }
            Bitmap bitmap = output.ToBitmap();
            output.Dispose();
            return bitmap;
        }

        private sealed class AlignmentCandidate
        {
            public double[] Homography;
            public int OrientationDegrees;
            public int OffsetX;
            public int OffsetY;
            public double Score;
        }
    }

    internal sealed class ComponentBounds
    {
        public ComponentBounds(int label, int width, int height)
        {
            Label = label;
            Left = width;
            Top = height;
            Right = -1;
            Bottom = -1;
        }

        public int Label;
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int PixelCount;
        public double Score;

        public void Include(int x, int y)
        {
            if (x < Left) Left = x;
            if (x > Right) Right = x;
            if (y < Top) Top = y;
            if (y > Bottom) Bottom = y;
            PixelCount++;
        }
    }

    internal static class Homography
    {
        public static double[] CreateDestinationToSource(
            ImagePoint[] sourceCorners,
            int destinationWidth,
            int destinationHeight)
        {
            if (sourceCorners == null || sourceCorners.Length != 4)
            {
                return null;
            }

            double right = Math.Max(1, destinationWidth - 1);
            double bottom = Math.Max(1, destinationHeight - 1);
            double[,] destination =
            {
                { 0, 0 },
                { right, 0 },
                { right, bottom },
                { 0, bottom }
            };
            double[,] augmented = new double[8, 9];
            for (int i = 0; i < 4; i++)
            {
                double x = destination[i, 0];
                double y = destination[i, 1];
                double u = sourceCorners[i].X;
                double v = sourceCorners[i].Y;
                int row = i * 2;

                augmented[row, 0] = x;
                augmented[row, 1] = y;
                augmented[row, 2] = 1;
                augmented[row, 6] = -u * x;
                augmented[row, 7] = -u * y;
                augmented[row, 8] = u;

                augmented[row + 1, 3] = x;
                augmented[row + 1, 4] = y;
                augmented[row + 1, 5] = 1;
                augmented[row + 1, 6] = -v * x;
                augmented[row + 1, 7] = -v * y;
                augmented[row + 1, 8] = v;
            }

            if (!Solve(augmented, 8))
            {
                return null;
            }
            var result = new double[9];
            for (int i = 0; i < 8; i++)
            {
                result[i] = augmented[i, 8];
            }
            result[8] = 1.0;
            return result;
        }

        public static void Transform(
            double[] matrix,
            double x,
            double y,
            out double outputX,
            out double outputY)
        {
            double denominator = matrix[6] * x + matrix[7] * y + matrix[8];
            if (Math.Abs(denominator) < 1e-12)
            {
                outputX = -1;
                outputY = -1;
                return;
            }
            outputX = (matrix[0] * x + matrix[1] * y + matrix[2]) / denominator;
            outputY = (matrix[3] * x + matrix[4] * y + matrix[5]) / denominator;
        }

        private static bool Solve(double[,] matrix, int size)
        {
            for (int column = 0; column < size; column++)
            {
                int pivot = column;
                double pivotValue = Math.Abs(matrix[pivot, column]);
                for (int row = column + 1; row < size; row++)
                {
                    double value = Math.Abs(matrix[row, column]);
                    if (value > pivotValue)
                    {
                        pivot = row;
                        pivotValue = value;
                    }
                }
                if (pivotValue < 1e-10)
                {
                    return false;
                }
                if (pivot != column)
                {
                    for (int c = column; c <= size; c++)
                    {
                        double temporary = matrix[column, c];
                        matrix[column, c] = matrix[pivot, c];
                        matrix[pivot, c] = temporary;
                    }
                }

                double divisor = matrix[column, column];
                for (int c = column; c <= size; c++)
                {
                    matrix[column, c] /= divisor;
                }
                for (int row = 0; row < size; row++)
                {
                    if (row == column)
                    {
                        continue;
                    }
                    double factor = matrix[row, column];
                    if (Math.Abs(factor) < 1e-16)
                    {
                        continue;
                    }
                    for (int c = column; c <= size; c++)
                    {
                        matrix[row, c] -= factor * matrix[column, c];
                    }
                }
            }
            return true;
        }
    }

    public sealed class QuestionDetectionResult
    {
        public QuestionDetectionResult()
        {
            Regions = new List<NormalizedRectangle>();
            Message = String.Empty;
        }

        public List<NormalizedRectangle> Regions { get; internal set; }
        public int ColumnCount { get; internal set; }
        public double Confidence { get; internal set; }
        public string Message { get; internal set; }
    }

    /// <summary>
    /// Detects question blocks from the printed-ink layout. It does not OCR
    /// question numbers; returned regions are already in normal reading order
    /// (top-to-bottom in the left column, then the right column).
    /// </summary>
    public static class QuestionDetector
    {
        public static List<NormalizedRectangle> Detect(Bitmap template)
        {
            return DetectDetailed(template).Regions;
        }

        public static QuestionDetectionResult DetectDetailed(Bitmap template)
        {
            if (template == null)
            {
                throw new ArgumentNullException("template");
            }
            if (template.Width < 16 || template.Height < 16)
            {
                return new QuestionDetectionResult
                {
                    Regions = new List<NormalizedRectangle>
                    {
                        new NormalizedRectangle(0.02, 0.02, 0.96, 0.96)
                    },
                    ColumnCount = 1,
                    Confidence = 0.15,
                    Message = "模板尺寸过小，已建立整页题区。"
                };
            }

            using (PixelBuffer original = PixelBuffer.FromBitmap(template))
            using (PixelBuffer sample = original.CreateThumbnail(1000, 1400))
            {
                int width = sample.Width;
                int height = sample.Height;
                byte[] gray = sample.CreateGray();
                bool[] ink = ImageMath.CreateAdaptiveInkMask(gray, width, height);
                ink = ImageMath.RemoveIsolatedPixels(ink, width, height, 1);
                Rectangle content = FindContentBounds(ink, width, height);
                bool[] layoutInk = SuppressRulingLines(
                    ink, width, height, content);
                List<IntRange> columns = FindColumns(
                    layoutInk, width, height, content);
                var boxes = new List<Rectangle>();

                for (int i = 0; i < columns.Count; i++)
                {
                    boxes.AddRange(DetectColumnRegions(
                        layoutInk, width, height, columns[i], content));
                }

                boxes = RemoveLikelyHeaders(
                    boxes, layoutInk, width, height, columns);
                boxes = NormalizeAndMergeBoxes(boxes, width, height);
                boxes = RemoveShortLeadingHeader(
                    boxes, height, columns.Count);
                var regions = new List<NormalizedRectangle>();
                foreach (Rectangle box in boxes)
                {
                    double x = ImageMath.Clamp(box.Left / (double)width, 0, 1);
                    double y = ImageMath.Clamp(box.Top / (double)height, 0, 1);
                    double right = ImageMath.Clamp(box.Right / (double)width, x, 1);
                    double bottom = ImageMath.Clamp(box.Bottom / (double)height, y, 1);
                    if (right - x >= 0.025 && bottom - y >= 0.006)
                    {
                        regions.Add(new NormalizedRectangle(
                            x, y, right - x, bottom - y));
                    }
                }

                if (regions.Count == 0)
                {
                    double x = content.Left / (double)width;
                    double y = content.Top / (double)height;
                    double regionWidth = content.Width / (double)width;
                    double regionHeight = content.Height / (double)height;
                    regions.Add(new NormalizedRectangle(
                        x, y, regionWidth, regionHeight).Clamp());
                }

                double regularity = EstimateRegionRegularity(regions);
                double confidence = ImageMath.Clamp(
                    0.40 + Math.Min(0.30, regions.Count * 0.018) +
                    regularity * 0.22 +
                    (columns.Count == 2 ? 0.05 : 0), 0.20, 0.92);
                return new QuestionDetectionResult
                {
                    Regions = regions,
                    ColumnCount = columns.Count,
                    Confidence = confidence,
                    Message = regions.Count == 1
                        ? "仅检测到一个题区，建议在模板画布中检查并微调。"
                        : "已按阅读顺序检测 " + regions.Count + " 个题区。"
                };
            }
        }

        private static Rectangle FindContentBounds(bool[] ink, int width, int height)
        {
            int left = width;
            int top = height;
            int right = -1;
            int bottom = -1;
            int borderX = Math.Max(1, width / 100);
            int borderY = Math.Max(1, height / 100);

            for (int y = borderY; y < height - borderY; y++)
            {
                int row = y * width;
                for (int x = borderX; x < width - borderX; x++)
                {
                    if (!ink[row + x])
                    {
                        continue;
                    }
                    if (x < left) left = x;
                    if (x > right) right = x;
                    if (y < top) top = y;
                    if (y > bottom) bottom = y;
                }
            }

            if (right < left || bottom < top)
            {
                return new Rectangle(
                    width / 40, height / 40,
                    Math.Max(1, width - width / 20),
                    Math.Max(1, height - height / 20));
            }
            int paddingX = Math.Max(2, width / 80);
            int paddingY = Math.Max(2, height / 100);
            left = Math.Max(0, left - paddingX);
            right = Math.Min(width - 1, right + paddingX);
            top = Math.Max(0, top - paddingY);
            bottom = Math.Min(height - 1, bottom + paddingY);
            return Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
        }

        private static bool[] SuppressRulingLines(
            bool[] ink, int width, int height, Rectangle content)
        {
            bool[] output = (bool[])ink.Clone();
            int[] vertical = new int[width];
            int[] horizontal = new int[height];
            for (int y = content.Top; y < content.Bottom; y++)
            {
                int row = y * width;
                for (int x = content.Left; x < content.Right; x++)
                {
                    if (ink[row + x])
                    {
                        vertical[x]++;
                        horizontal[y]++;
                    }
                }
            }

            int verticalLimit = Math.Max(8, (int)Math.Round(content.Height * 0.58));
            int horizontalLimit = Math.Max(12, (int)Math.Round(content.Width * 0.72));
            bool[] removeColumn = new bool[width];
            bool[] removeRow = new bool[height];
            for (int x = content.Left; x < content.Right; x++)
            {
                removeColumn[x] = vertical[x] >= verticalLimit;
            }
            for (int y = content.Top; y < content.Bottom; y++)
            {
                removeRow[y] = horizontal[y] >= horizontalLimit;
            }
            for (int y = content.Top; y < content.Bottom; y++)
            {
                int row = y * width;
                for (int x = content.Left; x < content.Right; x++)
                {
                    if (removeColumn[x] || removeRow[y])
                    {
                        output[row + x] = false;
                    }
                }
            }
            return output;
        }

        private static List<IntRange> FindColumns(
            bool[] ink, int width, int height, Rectangle content)
        {
            int[] projection = new int[width];
            int startY = Math.Max(content.Top, height / 20);
            int endY = Math.Min(content.Bottom, height - height / 20);
            for (int y = startY; y < endY; y++)
            {
                int row = y * width;
                for (int x = content.Left; x < content.Right; x++)
                {
                    if (ink[row + x])
                    {
                        projection[x]++;
                    }
                }
            }
            projection = ImageMath.SmoothProjection(
                projection, Math.Max(1, width / 180));

            int searchLeft = Math.Max(content.Left + content.Width * 30 / 100,
                                      width * 30 / 100);
            int searchRight = Math.Min(content.Left + content.Width * 70 / 100,
                                       width * 70 / 100);
            if (searchRight <= searchLeft)
            {
                return new List<IntRange>
                {
                    new IntRange(content.Left, content.Right)
                };
            }

            double average = 0;
            int averageCount = 0;
            for (int x = content.Left; x < content.Right; x++)
            {
                average += projection[x];
                averageCount++;
            }
            average /= Math.Max(1, averageCount);

            int valley = searchLeft;
            for (int x = searchLeft + 1; x <= searchRight; x++)
            {
                if (projection[x] < projection[valley])
                {
                    valley = x;
                }
            }

            double valleyLimit = Math.Max(1.5, average * 0.38);
            int gapLeft = valley;
            int gapRight = valley + 1;
            while (gapLeft > content.Left && projection[gapLeft - 1] <= valleyLimit)
            {
                gapLeft--;
            }
            while (gapRight < content.Right && projection[gapRight] <= valleyLimit)
            {
                gapRight++;
            }

            int minimumGap = Math.Max(5, width / 55);
            int minimumColumn = Math.Max(30, content.Width / 4);
            bool dimensionsOkay =
                gapRight - gapLeft >= minimumGap &&
                gapLeft - content.Left >= minimumColumn &&
                content.Right - gapRight >= minimumColumn;
            if (!dimensionsOkay)
            {
                return new List<IntRange>
                {
                    new IntRange(content.Left, content.Right)
                };
            }

            int leftInk = CountInk(
                ink, width, content.Left, gapLeft, startY, endY);
            int rightInk = CountInk(
                ink, width, gapRight, content.Right, startY, endY);
            int totalInk = Math.Max(1, leftInk + rightInk);
            if (leftInk < totalInk * 0.17 || rightInk < totalInk * 0.17)
            {
                return new List<IntRange>
                {
                    new IntRange(content.Left, content.Right)
                };
            }

            int pad = Math.Max(1, width / 200);
            return new List<IntRange>
            {
                new IntRange(content.Left, Math.Min(content.Right, gapLeft + pad)),
                new IntRange(Math.Max(content.Left, gapRight - pad), content.Right)
            };
        }

        private static int CountInk(
            bool[] ink, int imageWidth,
            int left, int right, int top, int bottom)
        {
            int count = 0;
            for (int y = top; y < bottom; y++)
            {
                int row = y * imageWidth;
                for (int x = left; x < right; x++)
                {
                    if (ink[row + x])
                    {
                        count++;
                    }
                }
            }
            return count;
        }

        private static List<Rectangle> DetectColumnRegions(
            bool[] ink,
            int width,
            int height,
            IntRange column,
            Rectangle content)
        {
            int top = content.Top;
            int bottom = content.Bottom;
            int columnWidth = Math.Max(1, column.End - column.Start);
            int[] rows = new int[height];
            for (int y = top; y < bottom; y++)
            {
                int row = y * width;
                int count = 0;
                for (int x = column.Start; x < column.End; x++)
                {
                    if (ink[row + x])
                    {
                        count++;
                    }
                }
                rows[y] = count;
            }
            rows = ImageMath.SmoothProjection(rows, 1);
            int activeThreshold = Math.Max(2, columnWidth / 260);
            var bands = new List<LineBand>();
            int yPosition = top;
            while (yPosition < bottom)
            {
                while (yPosition < bottom && rows[yPosition] < activeThreshold)
                {
                    yPosition++;
                }
                if (yPosition >= bottom)
                {
                    break;
                }
                int bandTop = yPosition;
                while (yPosition < bottom && rows[yPosition] >= activeThreshold)
                {
                    yPosition++;
                }
                int bandBottom = yPosition;
                bands.Add(MeasureLine(
                    ink, width, column, bandTop, bandBottom));
            }

            bands = MergeCloseLines(
                bands, Math.Max(1, height / 900), ink, width, column);
            for (int i = bands.Count - 1; i >= 0; i--)
            {
                if (bands[i].InkCount < Math.Max(5, columnWidth / 90))
                {
                    bands.RemoveAt(i);
                }
            }
            if (bands.Count == 0)
            {
                return new List<Rectangle>();
            }

            var heights = new List<int>();
            var gaps = new List<int>();
            for (int i = 0; i < bands.Count; i++)
            {
                heights.Add(bands[i].Bottom - bands[i].Top);
                if (i > 0)
                {
                    gaps.Add(Math.Max(0, bands[i].Top - bands[i - 1].Bottom));
                }
            }
            double medianHeight = ImageMath.Median(heights);
            double medianGap = gaps.Count == 0 ? medianHeight : ImageMath.Median(gaps);

            var leftPositions = new List<int>();
            for (int i = 0; i < bands.Count; i++)
            {
                leftPositions.Add(bands[i].Left);
            }
            leftPositions.Sort();
            int baseLeft = leftPositions[
                Math.Min(leftPositions.Count - 1, leftPositions.Count / 5)];
            int nearLeftLimit = baseLeft + Math.Max(4, columnWidth / 14);
            double largeGap = Math.Max(
                height * 0.009,
                Math.Max(medianHeight * 0.72, medianGap * 1.75));

            var groupStarts = new List<int> { 0 };
            for (int i = 1; i < bands.Count; i++)
            {
                int gap = bands[i].Top - bands[i - 1].Bottom;
                bool nearLeft = bands[i].Left <= nearLeftLimit;
                bool previousNearLeft = bands[i - 1].Left <= nearLeftLimit;
                bool startsAtOrBeforePrevious =
                    bands[i].Left <= bands[i - 1].Left + columnWidth / 30;
                bool split = gap >= largeGap;
                if (!split && nearLeft &&
                    gap >= Math.Max(1.0, medianGap * 0.60) &&
                    startsAtOrBeforePrevious)
                {
                    split = true;
                }
                if (!split && nearLeft && !previousNearLeft &&
                    gap >= Math.Max(1.0, medianGap * 0.35))
                {
                    split = true;
                }
                if (split)
                {
                    groupStarts.Add(i);
                }
            }

            // If uniformly spaced, left-aligned one-line questions did not
            // produce a "large" gap. In that common layout, each line is a
            // separate question.
            if (groupStarts.Count == 1 && bands.Count >= 3)
            {
                int nearLeftCount = 0;
                for (int i = 0; i < bands.Count; i++)
                {
                    if (bands[i].Left <= nearLeftLimit)
                    {
                        nearLeftCount++;
                    }
                }
                if (nearLeftCount >= bands.Count * 0.72)
                {
                    groupStarts.Clear();
                    for (int i = 0; i < bands.Count; i++)
                    {
                        groupStarts.Add(i);
                    }
                }
            }

            var boxes = new List<Rectangle>();
            int horizontalPadding = Math.Max(2, width / 180);
            int verticalPadding = Math.Max(2, height / 300);
            for (int groupIndex = 0; groupIndex < groupStarts.Count; groupIndex++)
            {
                int startLine = groupStarts[groupIndex];
                int nextStartLine = groupIndex + 1 < groupStarts.Count
                    ? groupStarts[groupIndex + 1]
                    : bands.Count;
                int endLine = nextStartLine - 1;
                int regionTop;
                int regionBottom;
                if (groupIndex == 0)
                {
                    regionTop = Math.Max(content.Top,
                        bands[startLine].Top - verticalPadding);
                }
                else
                {
                    LineBand previous = bands[startLine - 1];
                    regionTop = (previous.Bottom + bands[startLine].Top) / 2;
                }
                if (nextStartLine < bands.Count)
                {
                    regionBottom =
                        (bands[endLine].Bottom + bands[nextStartLine].Top) / 2;
                }
                else
                {
                    regionBottom = Math.Min(content.Bottom,
                        bands[endLine].Bottom + Math.Max(
                            verticalPadding, (int)Math.Round(medianHeight * 0.45)));
                }
                int regionLeft = Math.Max(0, column.Start - horizontalPadding);
                int regionRight = Math.Min(width, column.End + horizontalPadding);
                if (regionBottom > regionTop)
                {
                    boxes.Add(Rectangle.FromLTRB(
                        regionLeft, regionTop, regionRight, regionBottom));
                }
            }
            return boxes;
        }

        private static LineBand MeasureLine(
            bool[] ink,
            int width,
            IntRange column,
            int top,
            int bottom)
        {
            var line = new LineBand
            {
                Top = top,
                Bottom = bottom,
                Left = column.End,
                Right = column.Start
            };
            for (int y = top; y < bottom; y++)
            {
                int row = y * width;
                for (int x = column.Start; x < column.End; x++)
                {
                    if (!ink[row + x])
                    {
                        continue;
                    }
                    if (x < line.Left) line.Left = x;
                    if (x > line.Right) line.Right = x;
                    line.InkCount++;
                }
            }
            if (line.Right < line.Left)
            {
                line.Left = column.Start;
                line.Right = column.Start;
            }
            return line;
        }

        private static List<LineBand> MergeCloseLines(
            List<LineBand> lines,
            int maximumGap,
            bool[] ink,
            int width,
            IntRange column)
        {
            if (lines.Count < 2)
            {
                return lines;
            }
            var merged = new List<LineBand>();
            LineBand current = lines[0];
            for (int i = 1; i < lines.Count; i++)
            {
                if (lines[i].Top - current.Bottom <= maximumGap)
                {
                    current = MeasureLine(
                        ink, width, column, current.Top, lines[i].Bottom);
                }
                else
                {
                    merged.Add(current);
                    current = lines[i];
                }
            }
            merged.Add(current);
            return merged;
        }

        private static List<Rectangle> RemoveLikelyHeaders(
            List<Rectangle> boxes,
            bool[] ink,
            int width,
            int height,
            List<IntRange> columns)
        {
            if (boxes.Count < 2)
            {
                return boxes;
            }
            var output = new List<Rectangle>(boxes);
            // A name/class line directly below the title is commonly the only
            // short, full-width block before a regular sequence of questions.
            // Remove that conservative single-column header pattern while
            // leaving a short first question alone when the following regions
            // are not substantially taller.
            if (columns.Count == 1 && output.Count >= 5)
            {
                output.Sort(delegate(Rectangle left, Rectangle right)
                {
                    return left.Top.CompareTo(right.Top);
                });
                var followingHeights = new List<int>();
                for (int index = 1; index < output.Count; index++)
                {
                    followingHeights.Add(output[index].Height);
                }
                double followingMedian = ImageMath.Median(followingHeights);
                Rectangle first = output[0];
                if (first.Bottom <= height * 0.14 &&
                    first.Height < followingMedian * 0.70)
                {
                    output.RemoveAt(0);
                }
            }
            int firstPairedQuestionTop = Int32.MaxValue;
            if (columns.Count == 2)
            {
                int split = (columns[0].End + columns[1].Start) / 2;
                for (int leftIndex = 0; leftIndex < boxes.Count; leftIndex++)
                {
                    if (boxes[leftIndex].Left >= split)
                    {
                        continue;
                    }
                    for (int rightIndex = 0; rightIndex < boxes.Count; rightIndex++)
                    {
                        if (boxes[rightIndex].Left < split)
                        {
                            continue;
                        }
                        int overlap = Math.Min(
                            boxes[leftIndex].Bottom,
                            boxes[rightIndex].Bottom) -
                            Math.Max(boxes[leftIndex].Top, boxes[rightIndex].Top);
                        if (overlap > Math.Min(
                            boxes[leftIndex].Height,
                            boxes[rightIndex].Height) * 0.30)
                        {
                            firstPairedQuestionTop = Math.Min(
                                firstPairedQuestionTop,
                                Math.Max(
                                    boxes[leftIndex].Top,
                                    boxes[rightIndex].Top));
                        }
                    }
                }
            }
            for (int i = output.Count - 1; i >= 0; i--)
            {
                Rectangle box = output[i];
                if (firstPairedQuestionTop != Int32.MaxValue &&
                    box.Bottom <= firstPairedQuestionTop &&
                    box.Top < height * 0.16)
                {
                    output.RemoveAt(i);
                    continue;
                }
                if (box.Top > height * 0.16 || box.Height > height * 0.09)
                {
                    continue;
                }
                int inkLeft = box.Right;
                int inkRight = box.Left;
                for (int y = box.Top; y < box.Bottom; y++)
                {
                    int row = y * width;
                    for (int x = box.Left; x < box.Right; x++)
                    {
                        if (ink[row + x])
                        {
                            if (x < inkLeft) inkLeft = x;
                            if (x > inkRight) inkRight = x;
                        }
                    }
                }
                if (inkRight <= inkLeft)
                {
                    continue;
                }
                int leftSpace = inkLeft - box.Left;
                int rightSpace = box.Right - inkRight;
                bool centered = leftSpace > box.Width * 0.13 &&
                                rightSpace > box.Width * 0.13;
                bool narrow = inkRight - inkLeft < box.Width * 0.66;
                if (centered && narrow)
                {
                    output.RemoveAt(i);
                }
            }
            return output;
        }

        private static List<Rectangle> NormalizeAndMergeBoxes(
            List<Rectangle> boxes, int width, int height)
        {
            var output = new List<Rectangle>();
            foreach (Rectangle original in boxes)
            {
                Rectangle box = Rectangle.Intersect(
                    original, new Rectangle(0, 0, width, height));
                if (box.Width < Math.Max(8, width / 50) ||
                    box.Height < Math.Max(3, height / 220))
                {
                    continue;
                }
                if (output.Count > 0)
                {
                    Rectangle previous = output[output.Count - 1];
                    bool sameColumn =
                        Math.Abs(previous.Left - box.Left) < width / 30 &&
                        Math.Abs(previous.Right - box.Right) < width / 30;
                    int overlap = previous.Bottom - box.Top;
                    bool substantiallyOverlapping =
                        overlap > Math.Min(previous.Height, box.Height) * 0.18;
                    if (sameColumn && substantiallyOverlapping)
                    {
                        output[output.Count - 1] = Rectangle.Union(previous, box);
                        continue;
                    }
                }
                output.Add(box);
            }
            return output;
        }

        private static List<Rectangle> RemoveShortLeadingHeader(
            List<Rectangle> boxes,
            int pageHeight,
            int columnCount)
        {
            if (columnCount != 1 || boxes.Count < 5)
            {
                return boxes;
            }
            boxes.Sort(delegate(Rectangle left, Rectangle right)
            {
                return left.Top.CompareTo(right.Top);
            });
            var followingHeights = new List<int>();
            for (int index = 1; index < boxes.Count; index++)
            {
                followingHeights.Add(boxes[index].Height);
            }
            Rectangle first = boxes[0];
            double followingMedian = ImageMath.Median(followingHeights);
            if (first.Bottom <= pageHeight * 0.14 &&
                first.Height < followingMedian * 0.70)
            {
                boxes.RemoveAt(0);
            }
            return boxes;
        }

        private static double EstimateRegionRegularity(
            IList<NormalizedRectangle> regions)
        {
            if (regions == null || regions.Count <= 1)
            {
                return 0.25;
            }
            double meanHeight = 0;
            for (int i = 0; i < regions.Count; i++)
            {
                meanHeight += regions[i].Height;
            }
            meanHeight /= regions.Count;
            if (meanHeight <= 0)
            {
                return 0;
            }
            double deviation = 0;
            for (int i = 0; i < regions.Count; i++)
            {
                deviation += Math.Abs(regions[i].Height - meanHeight);
            }
            deviation /= regions.Count * meanHeight;
            return ImageMath.Clamp(1.0 - deviation, 0.0, 1.0);
        }

        private sealed class LineBand
        {
            public int Top;
            public int Bottom;
            public int Left;
            public int Right;
            public int InkCount;
        }
    }

    internal sealed class IntRange
    {
        public IntRange(int start, int end)
        {
            Start = start;
            End = end;
        }

        public int Start;
        public int End;
    }

    /// <summary>
    /// Immutable row-major mask of red pixels known to belong to the printed
    /// worksheet. It may use a different resolution from the aligned page;
    /// suppression maps coordinates proportionally.
    /// </summary>
    public sealed class RedSuppressionMask
    {
        private readonly byte[] _pixels;

        public RedSuppressionMask(int width, int height, byte[] rowMajorMask)
        {
            if (width < 1)
            {
                throw new ArgumentOutOfRangeException("width");
            }
            if (height < 1)
            {
                throw new ArgumentOutOfRangeException("height");
            }
            if (rowMajorMask == null)
            {
                throw new ArgumentNullException("rowMajorMask");
            }
            if (rowMajorMask.Length != checked(width * height))
            {
                throw new ArgumentException(
                    "掩膜长度必须等于 width × height。", "rowMajorMask");
            }
            Width = width;
            Height = height;
            _pixels = (byte[])rowMajorMask.Clone();
        }

        public int Width { get; private set; }
        public int Height { get; private set; }

        public bool IsSuppressed(int x, int y)
        {
            return x >= 0 && y >= 0 && x < Width && y < Height &&
                   _pixels[y * Width + x] != 0;
        }

        public byte[] CopyPixels()
        {
            return (byte[])_pixels.Clone();
        }

        internal bool IsSuppressedAt(
            int targetX,
            int targetY,
            int targetWidth,
            int targetHeight,
            int tolerancePixels)
        {
            if (targetWidth < 1 || targetHeight < 1)
            {
                return false;
            }
            int maskX = ImageMath.ClampInt(
                (int)Math.Floor((targetX + 0.5) * Width / targetWidth),
                0,
                Width - 1);
            int maskY = ImageMath.ClampInt(
                (int)Math.Floor((targetY + 0.5) * Height / targetHeight),
                0,
                Height - 1);
            int radiusX = tolerancePixels <= 0
                ? 0
                : Math.Max(
                    1,
                    (int)Math.Ceiling(
                        tolerancePixels * Width / (double)targetWidth));
            int radiusY = tolerancePixels <= 0
                ? 0
                : Math.Max(
                    1,
                    (int)Math.Ceiling(
                        tolerancePixels * Height / (double)targetHeight));
            for (int y = Math.Max(0, maskY - radiusY);
                 y <= Math.Min(Height - 1, maskY + radiusY);
                 y++)
            {
                int row = y * Width;
                for (int x = Math.Max(0, maskX - radiusX);
                     x <= Math.Min(Width - 1, maskX + radiusX);
                     x++)
                {
                    if (_pixels[row + x] != 0)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }

    public sealed class RedMaskResult
    {
        private readonly bool[] _mask;

        internal RedMaskResult(
            int width,
            int height,
            bool[] mask,
            int rawPixelCount,
            int redPixelCount,
            int suppressedPixelCount,
            int componentCount,
            Rectangle bounds,
            bool colorAmbiguous)
        {
            Width = width;
            Height = height;
            _mask = mask;
            RawPixelCount = rawPixelCount;
            RedPixelCount = redPixelCount;
            SuppressedPixelCount = suppressedPixelCount;
            ComponentCount = componentCount;
            Bounds = bounds;
            ColorAmbiguous = colorAmbiguous;
        }

        public int Width { get; private set; }
        public int Height { get; private set; }
        public int RawPixelCount { get; private set; }
        public int RedPixelCount { get; private set; }
        public int SuppressedPixelCount { get; private set; }
        public int ComponentCount { get; private set; }
        public Rectangle Bounds { get; private set; }
        public bool ColorAmbiguous { get; private set; }
        public double RedPixelRatio
        {
            get
            {
                return RedPixelCount / (double)Math.Max(1, Width * Height);
            }
        }

        public bool IsRed(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height)
            {
                return false;
            }
            return _mask[y * Width + x];
        }

        /// <summary>
        /// Creates a black/red diagnostic image suitable for the recognition
        /// preview. The caller owns the returned bitmap.
        /// </summary>
        public Bitmap CreatePreview()
        {
            var buffer = new PixelBuffer(Width, Height);
            for (int i = 0; i < Width * Height; i++)
            {
                int p = i * 3;
                if (_mask[i])
                {
                    buffer.Data[p] = 30;
                    buffer.Data[p + 1] = 30;
                    buffer.Data[p + 2] = 230;
                }
                else
                {
                    buffer.Data[p] = 255;
                    buffer.Data[p + 1] = 255;
                    buffer.Data[p + 2] = 255;
                }
            }
            Bitmap bitmap = buffer.ToBitmap();
            buffer.Dispose();
            return bitmap;
        }

        internal bool[] GetMask()
        {
            return _mask;
        }
    }

    public sealed class ClassificationResult
    {
        public ClassificationResult()
        {
            Reason = String.Empty;
            Decision = QuestionDecision.Unknown;
            MarkKind = RedMarkKind.Unknown;
        }

        public QuestionDecision Decision { get; internal set; }
        public bool IsCorrect { get; internal set; }
        public string Label
        {
            get
            {
                return Decision == QuestionDecision.Correct
                    ? "正确"
                    : Decision == QuestionDecision.Incorrect
                        ? "错误"
                        : "待复核";
            }
        }
        public RedMarkKind MarkKind { get; internal set; }
        public double Confidence { get; internal set; }
        public string Reason { get; internal set; }
        public double RedPixelRatio { get; internal set; }
        public int RedPixelCount { get; internal set; }
        public bool IsAnomaly { get; internal set; }
        public bool IsAbnormal { get { return IsAnomaly; } }
        public Rectangle RedBounds { get; internal set; }

        public QuestionResult ToQuestionResult(string questionId, string questionNumber)
        {
            var result = new QuestionResult
            {
                QuestionId = questionId,
                QuestionNumber = questionNumber,
                Confidence = Confidence,
                MarkKind = MarkKind,
                RecognitionNote = Reason,
                RequiresReview = IsAnomaly
            };
            result.SetAutomaticDecision(Decision);
            return result;
        }
    }

    /// <summary>
    /// Colour segmentation for common red, dark-red and pink teacher pens.
    /// Black print and pencil marks are rejected using both channel dominance
    /// and chroma, then tiny JPEG colour speckles are removed by components.
    /// </summary>
    public static class RedMaskExtractor
    {
        public static RedMaskResult Extract(Bitmap image)
        {
            if (image == null)
            {
                throw new ArgumentNullException("image");
            }
            return Extract(image, new NormalizedRectangle(0, 0, 1, 1));
        }

        public static RedMaskResult Extract(
            Bitmap image, RedSuppressionMask suppressionMask)
        {
            return Extract(
                image,
                new NormalizedRectangle(0, 0, 1, 1),
                suppressionMask,
                1);
        }

        public static RedMaskResult Extract(
            Bitmap alignedImage, NormalizedRectangle region)
        {
            return Extract(alignedImage, region, null, 0);
        }

        public static RedMaskResult Extract(
            Bitmap alignedImage,
            NormalizedRectangle region,
            RedSuppressionMask suppressionMask)
        {
            return Extract(alignedImage, region, suppressionMask, 1);
        }

        public static RedMaskResult Extract(
            Bitmap alignedImage,
            NormalizedRectangle region,
            RedSuppressionMask suppressionMask,
            int tolerancePixels)
        {
            if (alignedImage == null)
            {
                throw new ArgumentNullException("alignedImage");
            }
            if (tolerancePixels < 0)
            {
                throw new ArgumentOutOfRangeException("tolerancePixels");
            }
            Rectangle crop = ToPixelRectangle(
                region.Clamp(), alignedImage.Width, alignedImage.Height);
            using (PixelBuffer buffer = PixelBuffer.FromBitmapRegion(
                alignedImage, crop))
            {
                return Extract(
                    buffer,
                    new Rectangle(0, 0, buffer.Width, buffer.Height),
                    suppressionMask,
                    crop.Left,
                    crop.Top,
                    alignedImage.Width,
                    alignedImage.Height,
                    tolerancePixels);
            }
        }

        private static RedMaskResult Extract(
            PixelBuffer source,
            Rectangle crop,
            RedSuppressionMask suppressionMask,
            int sourceOriginX,
            int sourceOriginY,
            int fullImageWidth,
            int fullImageHeight,
            int tolerancePixels)
        {
            int width = Math.Max(1, crop.Width);
            int height = Math.Max(1, crop.Height);
            bool[] raw = new bool[width * height];
            bool[] weak = new bool[width * height];
            bool[] strong = new bool[width * height];
            int rawCount = 0;
            int redLikeCount = 0;
            int suppressedCount = 0;

            for (int y = 0; y < height; y++)
            {
                int sourceRow = (crop.Top + y) * source.Width * 3;
                int destinationRow = y * width;
                for (int x = 0; x < width; x++)
                {
                    int p = sourceRow + (crop.Left + x) * 3;
                    int b = source.Data[p];
                    int g = source.Data[p + 1];
                    int r = source.Data[p + 2];
                    int maximum = Math.Max(r, Math.Max(g, b));
                    int minimum = Math.Min(r, Math.Min(g, b));
                    int chroma = maximum - minimum;
                    bool redLike =
                        r >= 54 && chroma >= 8 &&
                        r >= g + 7 && r >= b + 6;
                    bool red =
                        (r >= 78 && r - g >= 18 && r - b >= 14 &&
                         r * 100 >= g * 116 && r * 100 >= b * 109) ||
                        (r >= 142 && r - g >= 22 && r - b >= 18) ||
                        (r >= 66 && r - g >= 24 && r - b >= 18 &&
                         maximum - minimum >= 31);
                    // A bright warm paper/shadow boundary can satisfy the
                    // loose faded-red branch after JPEG quantisation. It has
                    // high luminance and only mild red dominance, unlike the
                    // coloured core of a real red pen stroke.
                    bool brightWarmPaper =
                        r >= 220 && g >= 190 && b >= 175 &&
                        r - g <= 26 && r - b <= 42 &&
                        g - b >= 8;
                    if (brightWarmPaper)
                    {
                        red = false;
                    }
                    bool suppressed = suppressionMask != null &&
                        suppressionMask.IsSuppressedAt(
                            sourceOriginX + x,
                            sourceOriginY + y,
                            fullImageWidth,
                            fullImageHeight,
                            tolerancePixels);
                    if (suppressed)
                    {
                        if (red)
                        {
                            suppressedCount++;
                        }
                        redLike = false;
                        red = false;
                    }
                    int index = destinationRow + x;
                    if (redLike)
                    {
                        weak[index] = true;
                        redLikeCount++;
                    }
                    if (red)
                    {
                        raw[index] = true;
                        strong[index] =
                            r - g >= 48 && r - b >= 38 && chroma >= 52;
                        rawCount++;
                    }
                }
            }

            // A real steel-pen or ballpoint stroke is often only one or two
            // pixels wide after page alignment. JPEG compression and
            // anti-aliasing leave a few strict-red seed pixels surrounded by
            // a much longer, connected weak-red trace. Keep only weak pixels
            // connected to a strong seed so the stroke is reconstructed
            // without promoting unrelated warm paper/JPEG colour speckles.
            bool[] weakBridged =
                BridgeThinStrokes(weak, width, height);
            bool recoveredWithoutStrictSeed = false;
            // Strong, already well-sampled red marks should keep their
            // stricter outline. Expanding every anti-aliased fringe can turn
            // a normal check mark into a false cross after JPEG alignment.
            // Weak/dark steel-pen strokes still take the recovery path when
            // strict red seeds are scarce or most of the connected trace is
            // only weakly red.
            int scarceSeedThreshold = Math.Max(
                18,
                (int)Math.Round(
                    Math.Sqrt(width * height) * 0.18));
            bool recoverWeakTrace =
                rawCount < scarceSeedThreshold ||
                redLikeCount > Math.Max(
                    rawCount + 18,
                    (int)Math.Round(rawCount * 1.75));
            bool[] recovered = recoverWeakTrace
                ? RecoverConnectedWeakStrokes(
                    raw,
                    weakBridged,
                    source,
                    crop,
                    width,
                    height,
                    out recoveredWithoutStrictSeed)
                : (bool[])raw.Clone();
            bool[] bridged =
                BridgeThinStrokes(recovered, width, height);
            int minimumComponent = Math.Max(
                2, (int)Math.Round(Math.Sqrt(width * height) / 260.0));
            int componentCount;
            Rectangle bounds;
            bool[] filtered = FilterComponents(
                bridged, strong, width, height, minimumComponent,
                out componentCount, out bounds);
            int filteredCount = 0;
            for (int i = 0; i < filtered.Length; i++)
            {
                if (filtered[i])
                {
                    filteredCount++;
                }
            }

            bool ambiguous =
                (redLikeCount > Math.Max(24, rawCount * 3) && rawCount > 0) ||
                (rawCount > Math.Max(20, filteredCount * 4)) ||
                recoveredWithoutStrictSeed;
            return new RedMaskResult(
                width, height, filtered, rawCount, filteredCount,
                suppressedCount,
                componentCount, bounds, ambiguous);
        }

        private static bool[] RecoverConnectedWeakStrokes(
            bool[] seed,
            bool[] weak,
            PixelBuffer source,
            Rectangle crop,
            int width,
            int height,
            out bool recoveredWithoutStrictSeed)
        {
            int total = checked(width * height);
            bool[] visited = new bool[total];
            bool[] output = (bool[])seed.Clone();
            int[] queue = new int[total];
            recoveredWithoutStrictSeed = false;

            for (int start = 0; start < total; start++)
            {
                if (!weak[start] || visited[start])
                {
                    continue;
                }

                int head = 0;
                int tail = 0;
                bool touchesSeed = false;
                int left = width;
                int top = height;
                int right = -1;
                int bottom = -1;
                double dominanceTotal = 0;
                queue[tail++] = start;
                visited[start] = true;
                while (head < tail)
                {
                    int index = queue[head++];
                    if (seed[index])
                    {
                        touchesSeed = true;
                    }
                    int y = index / width;
                    int x = index - y * width;
                    if (x < left) left = x;
                    if (x > right) right = x;
                    if (y < top) top = y;
                    if (y > bottom) bottom = y;
                    int pixel =
                        ((crop.Top + y) * source.Width +
                         crop.Left + x) * 3;
                    int blue = source.Data[pixel];
                    int green = source.Data[pixel + 1];
                    int red = source.Data[pixel + 2];
                    dominanceTotal += Math.Max(
                        0,
                        Math.Min(red - green, red - blue));
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int nextY = y + dy;
                        if (nextY < 0 || nextY >= height)
                        {
                            continue;
                        }
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0)
                            {
                                continue;
                            }
                            int nextX = x + dx;
                            if (nextX < 0 || nextX >= width)
                            {
                                continue;
                            }
                            int next = nextY * width + nextX;
                            if (weak[next] && !visited[next])
                            {
                                visited[next] = true;
                                queue[tail++] = next;
                            }
                        }
                    }
                }

                int boundsWidth = right < left
                    ? 0
                    : right - left + 1;
                int boundsHeight = bottom < top
                    ? 0
                    : bottom - top + 1;
                int boundsArea = checked(
                    Math.Max(1, boundsWidth) *
                    Math.Max(1, boundsHeight));
                double fillRatio =
                    tail / (double)Math.Max(1, boundsArea);
                int maximumBoundsArea = Math.Max(
                    384,
                    (int)Math.Round(total * 0.12));
                int maximumWeakPixels = Math.Max(
                    160,
                    (int)Math.Round(total * 0.04));
                bool boundedStroke =
                    boundsArea <= maximumBoundsArea &&
                    tail <= maximumWeakPixels;
                bool lineLike =
                    fillRatio <= 0.58 ||
                    Math.Min(boundsWidth, boundsHeight) <= 4;
                double aspect = boundsWidth /
                    (double)Math.Max(1, boundsHeight);
                bool markSizedGeometry =
                    Math.Min(boundsWidth, boundsHeight) >= 5 &&
                    Math.Max(boundsWidth, boundsHeight) >= 10 &&
                    aspect >= 0.42 &&
                    aspect <= 2.40;
                double darkBackgroundDensity =
                    EstimateDarkBackgroundDensity(
                        source,
                        crop,
                        weak,
                        width,
                        height,
                        left,
                        top,
                        right,
                        bottom);
                bool awayFromPrintedBlack =
                    darkBackgroundDensity < 0.11;
                double averageDominance =
                    dominanceTotal / Math.Max(1, tail);
                int minimumWeakOnlyPixels = Math.Max(
                    10,
                    (int)Math.Round(Math.Sqrt(total) * 0.035));
                bool coherentWeakOnlyStroke =
                    !touchesSeed &&
                    tail >= minimumWeakOnlyPixels &&
                    fillRatio <= 0.44 &&
                    averageDominance >= 9.5 &&
                    darkBackgroundDensity < 0.065;

                if ((!touchesSeed && !coherentWeakOnlyStroke) ||
                    !boundedStroke ||
                    !lineLike ||
                    !markSizedGeometry ||
                    !awayFromPrintedBlack)
                {
                    continue;
                }
                if (coherentWeakOnlyStroke)
                {
                    recoveredWithoutStrictSeed = true;
                }
                for (int index = 0; index < tail; index++)
                {
                    output[queue[index]] = true;
                }
            }
            return output;
        }

        private static double EstimateDarkBackgroundDensity(
            PixelBuffer source,
            Rectangle crop,
            bool[] weak,
            int width,
            int height,
            int left,
            int top,
            int right,
            int bottom)
        {
            const int margin = 3;
            int scanLeft = Math.Max(0, left - margin);
            int scanTop = Math.Max(0, top - margin);
            int scanRight = Math.Min(width - 1, right + margin);
            int scanBottom = Math.Min(height - 1, bottom + margin);
            int dark = 0;
            int samples = 0;

            for (int y = scanTop; y <= scanBottom; y++)
            {
                int sourceRow = (crop.Top + y) * source.Width * 3;
                int localRow = y * width;
                for (int x = scanLeft; x <= scanRight; x++)
                {
                    int local = localRow + x;
                    if (weak[local])
                    {
                        continue;
                    }
                    int pixel = sourceRow + (crop.Left + x) * 3;
                    int blue = source.Data[pixel];
                    int green = source.Data[pixel + 1];
                    int red = source.Data[pixel + 2];
                    int maximum = Math.Max(
                        red,
                        Math.Max(green, blue));
                    int minimum = Math.Min(
                        red,
                        Math.Min(green, blue));
                    int luminance =
                        (red * 77 + green * 150 + blue * 29) >> 8;
                    bool neutralDark =
                        luminance < 170 &&
                        maximum - minimum < 34;
                    if (neutralDark)
                    {
                        dark++;
                    }
                    samples++;
                }
            }
            return dark / (double)Math.Max(1, samples);
        }

        private static Rectangle ToPixelRectangle(
            NormalizedRectangle region, int width, int height)
        {
            int left = ImageMath.ClampInt(
                (int)Math.Floor(region.X * width), 0, Math.Max(0, width - 1));
            int top = ImageMath.ClampInt(
                (int)Math.Floor(region.Y * height), 0, Math.Max(0, height - 1));
            int right = ImageMath.ClampInt(
                (int)Math.Ceiling(region.Right * width), left + 1, width);
            int bottom = ImageMath.ClampInt(
                (int)Math.Ceiling(region.Bottom * height), top + 1, height);
            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        private static bool[] BridgeThinStrokes(
            bool[] source, int width, int height)
        {
            bool[] output = (bool[])source.Clone();
            for (int y = 1; y < height - 1; y++)
            {
                int row = y * width;
                for (int x = 1; x < width - 1; x++)
                {
                    int index = row + x;
                    if (source[index])
                    {
                        continue;
                    }
                    bool horizontal = source[index - 1] && source[index + 1];
                    bool vertical = source[index - width] && source[index + width];
                    bool diagonalOne =
                        source[index - width - 1] && source[index + width + 1];
                    bool diagonalTwo =
                        source[index - width + 1] && source[index + width - 1];
                    if (horizontal || vertical || diagonalOne || diagonalTwo)
                    {
                        output[index] = true;
                    }
                }
            }
            return output;
        }

        private static bool[] FilterComponents(
            bool[] mask,
            bool[] strong,
            int width,
            int height,
            int minimumSize,
            out int componentCount,
            out Rectangle bounds)
        {
            int total = width * height;
            bool[] visited = new bool[total];
            bool[] output = new bool[total];
            int[] queue = new int[total];
            componentCount = 0;
            int overallLeft = width;
            int overallTop = height;
            int overallRight = -1;
            int overallBottom = -1;

            for (int start = 0; start < total; start++)
            {
                if (!mask[start] || visited[start])
                {
                    continue;
                }
                int head = 0;
                int tail = 0;
                int strongCount = 0;
                queue[tail++] = start;
                visited[start] = true;
                while (head < tail)
                {
                    int index = queue[head++];
                    if (strong[index])
                    {
                        strongCount++;
                    }
                    int y = index / width;
                    int x = index - y * width;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int neighbourY = y + dy;
                        if (neighbourY < 0 || neighbourY >= height)
                        {
                            continue;
                        }
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0)
                            {
                                continue;
                            }
                            int neighbourX = x + dx;
                            if (neighbourX < 0 || neighbourX >= width)
                            {
                                continue;
                            }
                            int neighbour = neighbourY * width + neighbourX;
                            if (mask[neighbour] && !visited[neighbour])
                            {
                                visited[neighbour] = true;
                                queue[tail++] = neighbour;
                            }
                        }
                    }
                }

                bool keep = tail >= minimumSize ||
                            (strongCount > 0 && tail >= Math.Max(1, minimumSize / 2));
                if (!keep)
                {
                    continue;
                }
                componentCount++;
                for (int i = 0; i < tail; i++)
                {
                    int index = queue[i];
                    output[index] = true;
                    int y = index / width;
                    int x = index - y * width;
                    if (x < overallLeft) overallLeft = x;
                    if (x > overallRight) overallRight = x;
                    if (y < overallTop) overallTop = y;
                    if (y > overallBottom) overallBottom = y;
                }
            }

            bounds = overallRight < overallLeft
                ? Rectangle.Empty
                : Rectangle.FromLTRB(
                    overallLeft, overallTop, overallRight + 1, overallBottom + 1);
            return output;
        }
    }

    /// <summary>
    /// Rule-based red-mark classifier. Absence of a significant red component
    /// and a complete tick are correct. Crosses, partial ticks/crosses,
    /// circles, question marks and every other significant red trace are
    /// incorrect. Ambiguous shapes are never silently promoted to "correct".
    /// </summary>
    public static class MarkClassifier
    {
        public static ClassificationResult Classify(
            Bitmap alignedImage, NormalizedRectangle region)
        {
            return Classify(alignedImage, region, null, 0);
        }

        public static ClassificationResult Classify(
            Bitmap alignedImage,
            NormalizedRectangle region,
            RedSuppressionMask suppressionMask)
        {
            return Classify(alignedImage, region, suppressionMask, 1);
        }

        public static ClassificationResult Classify(
            Bitmap alignedImage,
            NormalizedRectangle region,
            RedSuppressionMask suppressionMask,
            int tolerancePixels)
        {
            if (alignedImage == null)
            {
                throw new ArgumentNullException("alignedImage");
            }
            RedMaskResult mask = RedMaskExtractor.Extract(
                alignedImage,
                region,
                suppressionMask,
                tolerancePixels);
            return Classify(mask);
        }

        public static ClassificationResult ClassifyStrictAnyError(
            Bitmap alignedImage,
            NormalizedRectangle region)
        {
            return ClassifyStrictAnyError(
                alignedImage,
                region,
                null,
                0);
        }

        public static ClassificationResult ClassifyStrictAnyError(
            Bitmap alignedImage,
            NormalizedRectangle region,
            RedSuppressionMask suppressionMask,
            int tolerancePixels)
        {
            if (alignedImage == null)
            {
                throw new ArgumentNullException("alignedImage");
            }
            RedMaskResult mask = RedMaskExtractor.Extract(
                alignedImage,
                region,
                suppressionMask,
                tolerancePixels);
            return ClassifyStrictAnyError(mask);
        }

        public static ClassificationResult ClassifyStrictAnyError(
            RedMaskResult mask)
        {
            if (mask == null)
            {
                throw new ArgumentNullException("mask");
            }

            ClassificationResult combined = Classify(mask);
            List<MaskComponent> components =
                SelectSignificantComponents(
                    AnalyzeComponents(mask),
                    mask.RedPixelCount);
            if (components.Count <= 1)
            {
                return combined;
            }

            // A positive score such as "100" is intentionally made from
            // several disconnected glyphs. Keep a confident score together;
            // all other multi-component marks are inspected independently so
            // a small cross cannot be hidden by a larger complete tick.
            if (combined.MarkKind == RedMarkKind.CorrectAnnotation &&
                !combined.IsAnomaly)
            {
                return combined;
            }

            var componentResults = new List<ClassificationResult>();
            foreach (MaskComponent component in components)
            {
                RedMaskResult componentMask =
                    CreateComponentMask(mask, component);
                componentResults.Add(Classify(componentMask));
            }

            ClassificationResult error =
                componentResults.FirstOrDefault(item =>
                    item.Decision == QuestionDecision.Incorrect);
            if (error != null)
            {
                return CreateResult(
                    false,
                    error.MarkKind,
                    error.Confidence,
                    mask,
                    "整题范围内至少一个独立红笔符号表示错误；" +
                    "按照整题判断规则，本题判为错误。",
                    error.IsAnomaly ||
                    componentResults.Any(item => item.IsAnomaly));
            }

            ClassificationResult unresolved =
                componentResults.FirstOrDefault(item =>
                    item.Decision == QuestionDecision.Unknown);
            if (unresolved != null)
            {
                return new ClassificationResult
                {
                    Decision = QuestionDecision.Unknown,
                    IsCorrect = false,
                    MarkKind = RedMarkKind.Unknown,
                    Confidence = componentResults.Min(item =>
                        item.Confidence),
                    Reason =
                        "整题范围内存在无法确定的独立红笔符号，需要复核。",
                    RedPixelRatio = mask.RedPixelRatio,
                    RedPixelCount = mask.RedPixelCount,
                    RedBounds = mask.Bounds,
                    IsAnomaly = true
                };
            }

            return CreateResult(
                true,
                RedMarkKind.Tick,
                componentResults.Min(item => item.Confidence),
                mask,
                "整题范围内的多个独立红笔符号均为完整对勾，" +
                "且未发现错误标记，本题判为正确。",
                componentResults.Any(item => item.IsAnomaly));
        }

        public static ClassificationResult Classify(Bitmap questionImage)
        {
            if (questionImage == null)
            {
                throw new ArgumentNullException("questionImage");
            }
            return Classify(RedMaskExtractor.Extract(questionImage));
        }

        public static ClassificationResult Classify(RedMaskResult mask)
        {
            if (mask == null)
            {
                throw new ArgumentNullException("mask");
            }

            int area = Math.Max(1, mask.Width * mask.Height);
            int significantThreshold = Math.Max(
                6, (int)Math.Round(area * 0.000055));
            if (mask.RedPixelCount < significantThreshold)
            {
                double noiseFraction = mask.RedPixelCount /
                                       (double)Math.Max(1, significantThreshold);
                return CreateResult(
                    true,
                    RedMarkKind.None,
                    0.995 - noiseFraction * 0.10,
                    mask,
                    "未检测到显著红笔痕迹，按规则判为正确。",
                    mask.ColorAmbiguous && mask.RawPixelCount >= significantThreshold);
            }

            List<MaskComponent> components = AnalyzeComponents(mask);
            int largestComponentPixels = components.Count == 0
                ? 0
                : components[0].Points.Count;
            int coherentStrokeThreshold = Math.Max(
                5,
                Math.Min(
                    32,
                    (int)Math.Round(Math.Sqrt(area) * 0.045)));
            if (largestComponentPixels < coherentStrokeThreshold)
            {
                return CreateResult(
                    true,
                    RedMarkKind.None,
                    0.94,
                    mask,
                    "红色候选像素均为不连续的拍照或 JPEG 色噪点，按无红笔判为正确。",
                    mask.ColorAmbiguous ||
                    mask.RedPixelCount >= significantThreshold * 2);
            }

            List<MaskComponent> significant = SelectSignificantComponents(
                components, mask.RedPixelCount);
            if (significant.Count == 0)
            {
                return CreateResult(
                    true,
                    RedMarkKind.None,
                    0.88,
                    mask,
                    "仅检测到零散红色噪点，按无红笔判为正确。",
                    true);
            }

            Rectangle bounds = UnionBounds(significant);
            List<Point> points = CollectPoints(significant);
            ShapeEvidence shape = AnalyzeShape(points, bounds, mask);
            bool clipped = IsLikelyClipped(points, mask.Width, mask.Height);
            bool implausiblyLarge = mask.RedPixelRatio > 0.19;
            bool baseAnomaly = mask.ColorAmbiguous || clipped || implausiblyLarge;

            if (LooksLikePositiveScore(significant))
            {
                return CreateResult(
                    true,
                    RedMarkKind.CorrectAnnotation,
                    0.76,
                    mask,
                    "检测到类似“100/满分”的正向红笔批注，判为正确。",
                    baseAnomaly || significant.Count > 5);
            }

            // A printed-style question mark can look like a small open circle
            // plus a dot. Prefer its strong vertical-gap evidence before the
            // more general ellipse test.
            if (shape.QuestionScore >= 0.61)
            {
                return CreateResult(
                    false,
                    RedMarkKind.QuestionMark,
                    0.78 + Math.Min(0.18, (shape.QuestionScore - 0.61) * 0.55),
                    mask,
                    "检测到红色问号形态，判为错误。",
                    baseAnomaly);
            }

            if (shape.CircleScore >= 0.66)
            {
                RedMarkKind kind = shape.DoubleCircle
                    ? RedMarkKind.DoubleCircle
                    : RedMarkKind.Circle;
                return CreateResult(
                    false,
                    kind,
                    0.78 + Math.Min(0.19, (shape.CircleScore - 0.66) * 0.55),
                    mask,
                    shape.DoubleCircle
                        ? "检测到双圈红笔标记，按规则判为错误。"
                        : "检测到红圈标记，按规则判为错误。",
                    baseAnomaly);
            }

            if (shape.CrossScore >= 0.61)
            {
                return CreateResult(
                    false,
                    RedMarkKind.Cross,
                    0.80 + Math.Min(0.18, (shape.CrossScore - 0.61) * 0.55),
                    mask,
                    "检测到两条相交的红色斜线（叉），判为错误。",
                    baseAnomaly);
            }

            if (shape.CheckScore >= 0.64 &&
                shape.LeftArmScore >= 0.46 &&
                shape.RightArmScore >= 0.49)
            {
                double confidence = 0.78 +
                    Math.Min(0.20, (shape.CheckScore - 0.64) * 0.58);
                return CreateResult(
                    true,
                    RedMarkKind.Tick,
                    confidence,
                    mask,
                    "检测到两臂完整的红色对勾，判为正确。",
                    baseAnomaly || confidence < 0.82);
            }

            ShapeEvidence dominantTick;
            if (TryFindDominantCompleteTick(
                    significant,
                    mask,
                    out dominantTick))
            {
                double confidence = 0.76 +
                    Math.Min(
                        0.18,
                        (dominantTick.CheckScore - 0.76) * 0.70);
                return CreateResult(
                    true,
                    RedMarkKind.Tick,
                    confidence,
                    mask,
                    "主体红笔组件形成两臂完整对勾；其余仅为少量离散红色噪点，判为正确。",
                    true);
            }

            bool oneCheckArm =
                (shape.LeftArmScore >= 0.43 && shape.RightArmScore < 0.43) ||
                (shape.RightArmScore >= 0.45 && shape.LeftArmScore < 0.41);
            bool oneDiagonal = shape.OneDiagonalOnly;
            if (oneCheckArm || oneDiagonal)
            {
                double partialConfidence = Math.Max(
                    Math.Max(shape.LeftArmScore, shape.RightArmScore),
                    shape.SingleDiagonalScore);
                return CreateResult(
                    false,
                    RedMarkKind.PartialTickOrCross,
                    0.72 + Math.Min(0.20, partialConfidence * 0.22),
                    mask,
                    "红色笔迹仅形成半勾或半叉，按规则判为错误。",
                    baseAnomaly || partialConfidence < 0.56);
            }

            double otherConfidence = mask.RedPixelRatio > 0.001
                ? 0.74
                : 0.66;
            return CreateResult(
                false,
                RedMarkKind.OtherErrorMark,
                otherConfidence,
                mask,
                "检测到显著红笔痕迹，但形态不是完整对勾；按规则判为错误。",
                true);
        }

        private static bool TryFindDominantCompleteTick(
            IList<MaskComponent> components,
            RedMaskResult mask,
            out ShapeEvidence tick)
        {
            tick = null;
            if (components == null || components.Count < 2)
            {
                return false;
            }

            int totalPoints = 0;
            for (int index = 0; index < components.Count; index++)
            {
                totalPoints += components[index].Points.Count;
            }
            if (totalPoints < 1)
            {
                return false;
            }

            MaskComponent dominant = components[0];
            if (dominant.Points.Count / (double)totalPoints < 0.82)
            {
                return false;
            }
            ShapeEvidence evidence = AnalyzeShape(
                dominant.Points,
                dominant.Bounds,
                mask);
            if (evidence.QuestionScore >= 0.55 ||
                evidence.CircleScore >= 0.62 ||
                evidence.CrossScore >= 0.58 ||
                evidence.CheckScore < 0.76 ||
                evidence.LeftArmScore < 0.62 ||
                evidence.RightArmScore < 0.66)
            {
                return false;
            }
            tick = evidence;
            return true;
        }

        private static ClassificationResult CreateResult(
            bool correct,
            RedMarkKind kind,
            double confidence,
            RedMaskResult mask,
            string reason,
            bool anomaly)
        {
            confidence = ImageMath.Clamp(confidence, 0.01, 0.999);
            return new ClassificationResult
            {
                Decision = correct
                    ? QuestionDecision.Correct
                    : QuestionDecision.Incorrect,
                IsCorrect = correct,
                MarkKind = kind,
                Confidence = confidence,
                Reason = reason,
                RedPixelRatio = mask.RedPixelRatio,
                RedPixelCount = mask.RedPixelCount,
                RedBounds = mask.Bounds,
                IsAnomaly = anomaly || confidence < 0.65
            };
        }

        private static List<MaskComponent> AnalyzeComponents(RedMaskResult result)
        {
            bool[] mask = result.GetMask();
            int width = result.Width;
            int height = result.Height;
            int total = width * height;
            bool[] visited = new bool[total];
            int[] queue = new int[total];
            var components = new List<MaskComponent>();

            for (int start = 0; start < total; start++)
            {
                if (!mask[start] || visited[start])
                {
                    continue;
                }
                int head = 0;
                int tail = 0;
                queue[tail++] = start;
                visited[start] = true;
                var component = new MaskComponent(width, height);
                while (head < tail)
                {
                    int index = queue[head++];
                    int y = index / width;
                    int x = index - y * width;
                    component.Add(x, y);
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int neighbourY = y + dy;
                        if (neighbourY < 0 || neighbourY >= height)
                        {
                            continue;
                        }
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0)
                            {
                                continue;
                            }
                            int neighbourX = x + dx;
                            if (neighbourX < 0 || neighbourX >= width)
                            {
                                continue;
                            }
                            int neighbour = neighbourY * width + neighbourX;
                            if (mask[neighbour] && !visited[neighbour])
                            {
                                visited[neighbour] = true;
                                queue[tail++] = neighbour;
                            }
                        }
                    }
                }
                components.Add(component);
            }
            components.Sort(delegate(MaskComponent a, MaskComponent b)
            {
                return b.Points.Count.CompareTo(a.Points.Count);
            });
            return components;
        }

        private static RedMaskResult CreateComponentMask(
            RedMaskResult source,
            MaskComponent component)
        {
            const int padding = 3;
            Rectangle sourceBounds = component.Bounds;
            int left = Math.Max(0, sourceBounds.Left - padding);
            int top = Math.Max(0, sourceBounds.Top - padding);
            int right = Math.Min(
                source.Width,
                sourceBounds.Right + padding);
            int bottom = Math.Min(
                source.Height,
                sourceBounds.Bottom + padding);
            int width = Math.Max(1, right - left);
            int height = Math.Max(1, bottom - top);
            bool[] pixels = new bool[checked(width * height)];
            foreach (Point point in component.Points)
            {
                int x = point.X - left;
                int y = point.Y - top;
                if (x >= 0 && y >= 0 &&
                    x < width && y < height)
                {
                    pixels[y * width + x] = true;
                }
            }
            var mask = new RedMaskResult(
                width,
                height,
                pixels,
                component.Points.Count,
                component.Points.Count,
                0,
                1,
                new Rectangle(
                    sourceBounds.Left - left,
                    sourceBounds.Top - top,
                    sourceBounds.Width,
                    sourceBounds.Height),
                source.ColorAmbiguous);
            return mask;
        }

        private static List<MaskComponent> SelectSignificantComponents(
            List<MaskComponent> components, int totalRed)
        {
            var selected = new List<MaskComponent>();
            int minimum = Math.Max(2, (int)Math.Round(totalRed * 0.012));
            for (int i = 0; i < components.Count; i++)
            {
                if (components[i].Points.Count >= minimum)
                {
                    selected.Add(components[i]);
                }
            }
            return selected;
        }

        private static Rectangle UnionBounds(List<MaskComponent> components)
        {
            Rectangle bounds = components[0].Bounds;
            for (int i = 1; i < components.Count; i++)
            {
                bounds = Rectangle.Union(bounds, components[i].Bounds);
            }
            return bounds;
        }

        private static List<Point> CollectPoints(List<MaskComponent> components)
        {
            var points = new List<Point>();
            for (int i = 0; i < components.Count; i++)
            {
                points.AddRange(components[i].Points);
            }
            return points;
        }

        private static ShapeEvidence AnalyzeShape(
            List<Point> points,
            Rectangle bounds,
            RedMaskResult mask)
        {
            var evidence = new ShapeEvidence();
            if (points.Count < 4 || bounds.Width < 2 || bounds.Height < 2)
            {
                return evidence;
            }

            AnalyzeCircle(points, bounds, evidence);
            AnalyzeDiagonals(points, bounds, evidence);
            AnalyzeCheck(points, bounds, evidence);
            evidence.QuestionScore = AnalyzeQuestionMark(mask, bounds);
            return evidence;
        }

        private static void AnalyzeCircle(
            List<Point> points, Rectangle bounds, ShapeEvidence evidence)
        {
            double aspect = bounds.Width / (double)Math.Max(1, bounds.Height);
            if (aspect < 0.42 || aspect > 2.35 ||
                bounds.Width < 7 || bounds.Height < 7)
            {
                return;
            }
            double centerX = bounds.Left + (bounds.Width - 1) * 0.5;
            double centerY = bounds.Top + (bounds.Height - 1) * 0.5;
            double radiusX = Math.Max(1.0, bounds.Width * 0.5);
            double radiusY = Math.Max(1.0, bounds.Height * 0.5);
            int perimeter = 0;
            int inner = 0;
            bool[] angular = new bool[24];
            bool[] innerAngular = new bool[24];
            int outerRing = 0;
            int innerRing = 0;

            for (int i = 0; i < points.Count; i++)
            {
                double dx = (points[i].X - centerX) / radiusX;
                double dy = (points[i].Y - centerY) / radiusY;
                double radius = Math.Sqrt(dx * dx + dy * dy);
                if (radius >= 0.62 && radius <= 1.34)
                {
                    perimeter++;
                    int bin = (int)Math.Floor(
                        (Math.Atan2(dy, dx) + Math.PI) /
                        (Math.PI * 2.0) * angular.Length);
                    bin = ImageMath.ClampInt(bin, 0, angular.Length - 1);
                    angular[bin] = true;
                }
                if (radius < 0.50)
                {
                    inner++;
                }
                if (radius >= 0.79 && radius <= 1.28)
                {
                    outerRing++;
                }
                if (radius >= 0.34 && radius <= 0.69)
                {
                    innerRing++;
                    int bin = (int)Math.Floor(
                        (Math.Atan2(dy, dx) + Math.PI) /
                        (Math.PI * 2.0) * innerAngular.Length);
                    bin = ImageMath.ClampInt(bin, 0, innerAngular.Length - 1);
                    innerAngular[bin] = true;
                }
            }

            double angularCoverage = CountTrue(angular) / (double)angular.Length;
            double perimeterRatio = perimeter / (double)points.Count;
            double hollow = 1.0 - inner / (double)points.Count;
            evidence.CircleScore = ImageMath.Clamp(
                angularCoverage * 0.52 +
                perimeterRatio * 0.31 +
                hollow * 0.17, 0, 1);
            double innerCoverage = CountTrue(innerAngular) /
                                   (double)innerAngular.Length;
            evidence.DoubleCircle =
                evidence.CircleScore >= 0.66 &&
                innerCoverage >= 0.46 &&
                innerRing > points.Count * 0.16 &&
                outerRing > points.Count * 0.22;
        }

        private static void AnalyzeDiagonals(
            List<Point> points, Rectangle bounds, ShapeEvidence evidence)
        {
            if (bounds.Width < 5 || bounds.Height < 5)
            {
                return;
            }
            bool[] firstBins = new bool[10];
            bool[] secondBins = new bool[10];
            int first = 0;
            int second = 0;
            bool firstLow = false;
            bool firstHigh = false;
            bool secondLow = false;
            bool secondHigh = false;
            double tolerance = 0.13 +
                Math.Min(0.11, Math.Sqrt(points.Count) /
                Math.Max(bounds.Width, bounds.Height) * 0.08);

            for (int i = 0; i < points.Count; i++)
            {
                double u = (points[i].X - bounds.Left) /
                           (double)Math.Max(1, bounds.Width - 1);
                double v = (points[i].Y - bounds.Top) /
                           (double)Math.Max(1, bounds.Height - 1);
                int bin = ImageMath.ClampInt(
                    (int)Math.Floor(u * firstBins.Length),
                    0, firstBins.Length - 1);
                if (Math.Abs(v - u) <= tolerance)
                {
                    first++;
                    firstBins[bin] = true;
                    if (u < 0.25) firstLow = true;
                    if (u > 0.75) firstHigh = true;
                }
                if (Math.Abs(v - (1.0 - u)) <= tolerance)
                {
                    second++;
                    secondBins[bin] = true;
                    if (u < 0.25) secondLow = true;
                    if (u > 0.75) secondHigh = true;
                }
            }

            double firstCoverage = CountTrue(firstBins) /
                                   (double)firstBins.Length;
            double secondCoverage = CountTrue(secondBins) /
                                    (double)secondBins.Length;
            double firstSupport = first / (double)points.Count;
            double secondSupport = second / (double)points.Count;
            double endpointScore =
                ((firstLow && firstHigh) ? 0.5 : 0) +
                ((secondLow && secondHigh) ? 0.5 : 0);
            evidence.CrossScore = ImageMath.Clamp(
                Math.Min(firstCoverage, secondCoverage) * 0.43 +
                Math.Min(1.0, (firstSupport + secondSupport) * 0.72) * 0.34 +
                endpointScore * 0.23, 0, 1);
            evidence.SingleDiagonalScore = Math.Max(
                firstCoverage * 0.62 + firstSupport * 0.38,
                secondCoverage * 0.62 + secondSupport * 0.38);
            evidence.OneDiagonalOnly =
                evidence.SingleDiagonalScore >= 0.54 &&
                Math.Min(firstCoverage, secondCoverage) < 0.38;
        }

        private static void AnalyzeCheck(
            List<Point> points, Rectangle bounds, ShapeEvidence evidence)
        {
            if (bounds.Width < 6 || bounds.Height < 5)
            {
                return;
            }
            int bottomLimit = bounds.Top +
                (int)Math.Round(bounds.Height * 0.76);
            double vertexX = 0;
            double vertexY = 0;
            int bottomPoints = 0;
            for (int i = 0; i < points.Count; i++)
            {
                if (points[i].Y >= bottomLimit)
                {
                    vertexX += points[i].X;
                    vertexY += points[i].Y;
                    bottomPoints++;
                }
            }
            if (bottomPoints == 0)
            {
                return;
            }
            vertexX /= bottomPoints;
            vertexY /= bottomPoints;
            double normalizedVertex =
                (vertexX - bounds.Left) / Math.Max(1.0, bounds.Width - 1.0);
            if (normalizedVertex < 0.08 || normalizedVertex > 0.74)
            {
                return;
            }

            evidence.LeftArmScore = ArmScore(
                points, bounds, vertexX, vertexY, true);
            evidence.RightArmScore = ArmScore(
                points, bounds, vertexX, vertexY, false);
            double balance = Math.Min(
                evidence.LeftArmScore, evidence.RightArmScore);
            double strength = Math.Max(
                evidence.LeftArmScore, evidence.RightArmScore);
            double vertexScore =
                normalizedVertex >= 0.16 && normalizedVertex <= 0.62 ? 1.0 : 0.55;
            evidence.CheckScore = ImageMath.Clamp(
                balance * 0.62 + strength * 0.25 + vertexScore * 0.13, 0, 1);
        }

        private static double ArmScore(
            List<Point> points,
            Rectangle bounds,
            double vertexX,
            double vertexY,
            bool leftArm)
        {
            var arm = new List<Point>();
            double vertexTolerance = Math.Max(2.0, bounds.Width * 0.06);
            for (int i = 0; i < points.Count; i++)
            {
                bool side = leftArm
                    ? points[i].X <= vertexX + vertexTolerance
                    : points[i].X >= vertexX - vertexTolerance;
                if (side && points[i].Y <= vertexY + bounds.Height * 0.08)
                {
                    arm.Add(points[i]);
                }
            }
            if (arm.Count < 3)
            {
                return 0;
            }

            double meanX = 0;
            double meanY = 0;
            int minX = Int32.MaxValue;
            int maxX = Int32.MinValue;
            int minY = Int32.MaxValue;
            int maxY = Int32.MinValue;
            for (int i = 0; i < arm.Count; i++)
            {
                meanX += arm[i].X;
                meanY += arm[i].Y;
                if (arm[i].X < minX) minX = arm[i].X;
                if (arm[i].X > maxX) maxX = arm[i].X;
                if (arm[i].Y < minY) minY = arm[i].Y;
                if (arm[i].Y > maxY) maxY = arm[i].Y;
            }
            meanX /= arm.Count;
            meanY /= arm.Count;

            double numerator = 0;
            double denominator = 0;
            for (int i = 0; i < arm.Count; i++)
            {
                double dx = arm[i].X - meanX;
                numerator += dx * (arm[i].Y - meanY);
                denominator += dx * dx;
            }
            if (denominator < 0.5)
            {
                return 0;
            }
            double slope = numerator / denominator;
            bool slopeOkay = leftArm ? slope > 0.12 : slope < -0.12;
            if (!slopeOkay)
            {
                return 0;
            }

            double intercept = meanY - slope * meanX;
            double residual = 0;
            double yVariation = 0;
            bool[] bins = new bool[7];
            for (int i = 0; i < arm.Count; i++)
            {
                double predicted = slope * arm[i].X + intercept;
                residual += Math.Abs(arm[i].Y - predicted);
                yVariation += Math.Abs(arm[i].Y - meanY);
                double u = (arm[i].X - minX) / Math.Max(1.0, maxX - minX);
                int bin = ImageMath.ClampInt(
                    (int)Math.Floor(u * bins.Length), 0, bins.Length - 1);
                bins[bin] = true;
            }
            double lineFit = 1.0 - residual /
                Math.Max(1.0, yVariation + arm.Count * 0.7);
            double xSpan = (maxX - minX) / (double)Math.Max(1, bounds.Width - 1);
            double ySpan = (maxY - minY) / (double)Math.Max(1, bounds.Height - 1);
            double continuity = CountTrue(bins) / (double)bins.Length;
            double requiredXSpan = leftArm ? 0.13 : 0.28;
            double spanScore = ImageMath.Clamp(
                Math.Min(xSpan / requiredXSpan, ySpan / 0.22) * 0.5, 0, 1);
            return ImageMath.Clamp(
                ImageMath.Clamp(lineFit, 0, 1) * 0.38 +
                continuity * 0.34 +
                spanScore * 0.28, 0, 1);
        }

        private static double AnalyzeQuestionMark(
            RedMaskResult mask, Rectangle bounds)
        {
            if (bounds.Height < 8 ||
                bounds.Height < bounds.Width * 1.10)
            {
                return 0;
            }
            bool[] data = mask.GetMask();
            int width = mask.Width;
            int searchStart = bounds.Top + bounds.Height / 2;
            int searchEnd = bounds.Bottom - Math.Max(1, bounds.Height / 9);
            int bestRow = -1;
            int bestCount = Int32.MaxValue;
            int topInk = 0;
            int bottomInk = 0;

            for (int y = bounds.Top; y < bounds.Bottom; y++)
            {
                int rowCount = 0;
                int row = y * width;
                for (int x = bounds.Left; x < bounds.Right; x++)
                {
                    if (data[row + x])
                    {
                        rowCount++;
                    }
                }
                if (y < searchStart)
                {
                    topInk += rowCount;
                }
                if (y > searchEnd)
                {
                    bottomInk += rowCount;
                }
                if (y >= searchStart && y <= searchEnd && rowCount < bestCount)
                {
                    bestCount = rowCount;
                    bestRow = y;
                }
            }
            if (bestRow < 0 || topInk == 0 || bottomInk == 0)
            {
                return 0;
            }

            int bridgeLimit = Math.Max(1, bounds.Width / 12);
            double gapScore = bestCount <= bridgeLimit ? 1.0 : 0.3;
            double dotRatio = bottomInk / (double)Math.Max(1, topInk);
            double dotScore = dotRatio >= 0.025 && dotRatio <= 0.42
                ? 1.0
                : ImageMath.Clamp(1.0 - Math.Abs(dotRatio - 0.18) * 3.0, 0, 1);
            double aspectScore = ImageMath.Clamp(
                bounds.Height / (double)Math.Max(1, bounds.Width) / 2.2, 0, 1);
            return gapScore * 0.44 + dotScore * 0.34 + aspectScore * 0.22;
        }

        private static bool LooksLikePositiveScore(
            List<MaskComponent> components)
        {
            if (components.Count < 2 || components.Count > 6)
            {
                return false;
            }
            var ordered = new List<MaskComponent>(components);
            ordered.Sort(delegate(MaskComponent a, MaskComponent b)
            {
                return a.Bounds.Left.CompareTo(b.Bounds.Left);
            });

            int circleCount = 0;
            int narrowCount = 0;
            double averageCenterY = 0;
            for (int i = 0; i < ordered.Count; i++)
            {
                Rectangle bounds = ordered[i].Bounds;
                averageCenterY += bounds.Top + bounds.Height * 0.5;
                var evidence = new ShapeEvidence();
                AnalyzeCircle(ordered[i].Points, bounds, evidence);
                if (evidence.CircleScore >= 0.63)
                {
                    circleCount++;
                }
                if (bounds.Height >= bounds.Width * 1.65)
                {
                    narrowCount++;
                }
            }
            averageCenterY /= ordered.Count;
            double maximumDeviation = 0;
            for (int i = 0; i < ordered.Count; i++)
            {
                double center = ordered[i].Bounds.Top +
                                ordered[i].Bounds.Height * 0.5;
                maximumDeviation = Math.Max(
                    maximumDeviation, Math.Abs(center - averageCenterY));
            }
            double averageHeight = 0;
            for (int i = 0; i < ordered.Count; i++)
            {
                averageHeight += ordered[i].Bounds.Height;
            }
            averageHeight /= ordered.Count;
            bool sameLine = maximumDeviation <= Math.Max(3.0, averageHeight * 0.45);
            return sameLine &&
                   circleCount >= 2 &&
                   narrowCount >= 1 &&
                   ordered.Count >= 3;
        }

        private static bool IsLikelyClipped(
            List<Point> points, int width, int height)
        {
            int edge = 0;
            for (int i = 0; i < points.Count; i++)
            {
                if (points[i].X <= 1 || points[i].Y <= 1 ||
                    points[i].X >= width - 2 || points[i].Y >= height - 2)
                {
                    edge++;
                }
            }
            return edge > Math.Max(5, points.Count * 0.18);
        }

        private static int CountTrue(bool[] values)
        {
            int count = 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i])
                {
                    count++;
                }
            }
            return count;
        }

        private sealed class ShapeEvidence
        {
            public double CircleScore;
            public bool DoubleCircle;
            public double CrossScore;
            public double SingleDiagonalScore;
            public bool OneDiagonalOnly;
            public double QuestionScore;
            public double CheckScore;
            public double LeftArmScore;
            public double RightArmScore;
        }
    }

    internal sealed class MaskComponent
    {
        public MaskComponent(int imageWidth, int imageHeight)
        {
            Points = new List<Point>();
            Bounds = new Rectangle(imageWidth, imageHeight, 0, 0);
        }

        public List<Point> Points;
        public Rectangle Bounds;

        public void Add(int x, int y)
        {
            Points.Add(new Point(x, y));
            if (Bounds.Width == 0 && Bounds.Height == 0)
            {
                Bounds = new Rectangle(x, y, 1, 1);
                return;
            }
            int left = Math.Min(Bounds.Left, x);
            int top = Math.Min(Bounds.Top, y);
            int right = Math.Max(Bounds.Right - 1, x);
            int bottom = Math.Max(Bounds.Bottom - 1, y);
            Bounds = Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
        }
    }

    /// <summary>
    /// Packed BGR buffer. LockBits is used only at the file boundary; all hot
    /// recognition loops access this array directly.
    /// </summary>
    internal sealed class PixelBuffer : IDisposable
    {
        public PixelBuffer(int width, int height)
        {
            if (width < 1 || height < 1)
            {
                throw new ArgumentOutOfRangeException("width");
            }
            Width = width;
            Height = height;
            Data = new byte[checked(width * height * 3)];
        }

        public int Width { get; private set; }
        public int Height { get; private set; }
        public byte[] Data { get; private set; }

        public static PixelBuffer FromBitmap(Bitmap source)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }
            var normalized = new Bitmap(
                source.Width, source.Height, PixelFormat.Format24bppRgb);
            try
            {
                using (Graphics graphics = Graphics.FromImage(normalized))
                {
                    graphics.Clear(Color.White);
                    graphics.DrawImage(
                        source,
                        new Rectangle(0, 0, source.Width, source.Height),
                        0,
                        0,
                        source.Width,
                        source.Height,
                        GraphicsUnit.Pixel);
                }
                return CopyFrom24BppBitmap(normalized);
            }
            finally
            {
                normalized.Dispose();
            }
        }

        public static PixelBuffer FromBitmapRegion(
            Bitmap source, Rectangle sourceRegion)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }
            Rectangle valid = Rectangle.Intersect(
                sourceRegion, new Rectangle(0, 0, source.Width, source.Height));
            if (valid.Width < 1 || valid.Height < 1)
            {
                throw new ArgumentException("裁剪区域不在图像范围内。", "sourceRegion");
            }

            var normalized = new Bitmap(
                valid.Width, valid.Height, PixelFormat.Format24bppRgb);
            try
            {
                using (Graphics graphics = Graphics.FromImage(normalized))
                {
                    graphics.Clear(Color.White);
                    graphics.DrawImage(
                        source,
                        new Rectangle(0, 0, valid.Width, valid.Height),
                        valid.Left,
                        valid.Top,
                        valid.Width,
                        valid.Height,
                        GraphicsUnit.Pixel);
                }
                return CopyFrom24BppBitmap(normalized);
            }
            finally
            {
                normalized.Dispose();
            }
        }

        public PixelBuffer CreateThumbnail(int maximumWidth, int maximumHeight)
        {
            if (maximumWidth < 1 || maximumHeight < 1)
            {
                throw new ArgumentOutOfRangeException("maximumWidth");
            }
            double scale = Math.Min(
                1.0,
                Math.Min(
                    maximumWidth / (double)Width,
                    maximumHeight / (double)Height));
            int targetWidth = Math.Max(1, (int)Math.Round(Width * scale));
            int targetHeight = Math.Max(1, (int)Math.Round(Height * scale));
            if (targetWidth == Width && targetHeight == Height)
            {
                var copy = new PixelBuffer(Width, Height);
                Buffer.BlockCopy(Data, 0, copy.Data, 0, Data.Length);
                return copy;
            }

            var output = new PixelBuffer(targetWidth, targetHeight);
            double scaleX = (Width - 1.0) / Math.Max(1.0, targetWidth - 1.0);
            double scaleY = (Height - 1.0) / Math.Max(1.0, targetHeight - 1.0);
            for (int y = 0; y < targetHeight; y++)
            {
                int row = y * targetWidth * 3;
                double sourceY = y * scaleY;
                for (int x = 0; x < targetWidth; x++)
                {
                    SampleBgr(x * scaleX, sourceY, output.Data, row + x * 3);
                }
            }
            return output;
        }

        public byte[] CreateGray()
        {
            byte[] gray = new byte[Width * Height];
            for (int i = 0; i < gray.Length; i++)
            {
                int p = i * 3;
                gray[i] = (byte)((Data[p] * 29 +
                                  Data[p + 1] * 150 +
                                  Data[p + 2] * 77 + 128) >> 8);
            }
            return gray;
        }

        public GrayImage CreateGrayThumbnail(int width, int height)
        {
            var output = new GrayImage(width, height);
            double scaleX = (Width - 1.0) / Math.Max(1.0, width - 1.0);
            double scaleY = (Height - 1.0) / Math.Max(1.0, height - 1.0);
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                double sourceY = y * scaleY;
                for (int x = 0; x < width; x++)
                {
                    output.Data[row + x] = SampleGray(x * scaleX, sourceY);
                }
            }
            return output;
        }

        public byte SampleGray(double x, double y)
        {
            if (x < 0 || y < 0 || x > Width - 1 || y > Height - 1)
            {
                return 255;
            }
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            int x1 = Math.Min(Width - 1, x0 + 1);
            int y1 = Math.Min(Height - 1, y0 + 1);
            double fx = x - x0;
            double fy = y - y0;
            int p00 = (y0 * Width + x0) * 3;
            int p10 = (y0 * Width + x1) * 3;
            int p01 = (y1 * Width + x0) * 3;
            int p11 = (y1 * Width + x1) * 3;
            double b = Bilinear(
                Data[p00], Data[p10], Data[p01], Data[p11], fx, fy);
            double g = Bilinear(
                Data[p00 + 1], Data[p10 + 1],
                Data[p01 + 1], Data[p11 + 1], fx, fy);
            double r = Bilinear(
                Data[p00 + 2], Data[p10 + 2],
                Data[p01 + 2], Data[p11 + 2], fx, fy);
            return (byte)ImageMath.ClampInt(
                (int)Math.Round(b * 0.113 + g * 0.587 + r * 0.300), 0, 255);
        }

        public void SampleBgr(
            double x, double y, byte[] destination, int destinationIndex)
        {
            if (x < 0 || y < 0 || x > Width - 1 || y > Height - 1)
            {
                destination[destinationIndex] = 255;
                destination[destinationIndex + 1] = 255;
                destination[destinationIndex + 2] = 255;
                return;
            }
            int x0 = (int)Math.Floor(x);
            int y0 = (int)Math.Floor(y);
            int x1 = Math.Min(Width - 1, x0 + 1);
            int y1 = Math.Min(Height - 1, y0 + 1);
            double fx = x - x0;
            double fy = y - y0;
            int p00 = (y0 * Width + x0) * 3;
            int p10 = (y0 * Width + x1) * 3;
            int p01 = (y1 * Width + x0) * 3;
            int p11 = (y1 * Width + x1) * 3;
            for (int channel = 0; channel < 3; channel++)
            {
                double value = Bilinear(
                    Data[p00 + channel],
                    Data[p10 + channel],
                    Data[p01 + channel],
                    Data[p11 + channel],
                    fx,
                    fy);
                destination[destinationIndex + channel] =
                    (byte)ImageMath.ClampInt((int)Math.Round(value), 0, 255);
            }
        }

        public Bitmap ToBitmap()
        {
            var bitmap = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
            Rectangle rectangle = new Rectangle(0, 0, Width, Height);
            BitmapData data = bitmap.LockBits(
                rectangle, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                int rowBytes = Width * 3;
                int stride = data.Stride;
                for (int y = 0; y < Height; y++)
                {
                    int physicalRow = stride >= 0 ? y : Height - 1 - y;
                    IntPtr rowPointer = new IntPtr(
                        data.Scan0.ToInt64() + (long)physicalRow * Math.Abs(stride));
                    Marshal.Copy(Data, y * rowBytes, rowPointer, rowBytes);
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
            return bitmap;
        }

        public void Dispose()
        {
            Data = null;
        }

        private static double Bilinear(
            double topLeft,
            double topRight,
            double bottomLeft,
            double bottomRight,
            double fractionX,
            double fractionY)
        {
            double top = topLeft + (topRight - topLeft) * fractionX;
            double bottom = bottomLeft + (bottomRight - bottomLeft) * fractionX;
            return top + (bottom - top) * fractionY;
        }

        private static PixelBuffer CopyFrom24BppBitmap(Bitmap bitmap)
        {
            var output = new PixelBuffer(bitmap.Width, bitmap.Height);
            Rectangle rectangle = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            BitmapData data = bitmap.LockBits(
                rectangle, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int rowBytes = bitmap.Width * 3;
                int stride = data.Stride;
                for (int y = 0; y < bitmap.Height; y++)
                {
                    int physicalRow = stride >= 0
                        ? y
                        : bitmap.Height - 1 - y;
                    IntPtr rowPointer = new IntPtr(
                        data.Scan0.ToInt64() + (long)physicalRow * Math.Abs(stride));
                    Marshal.Copy(
                        rowPointer, output.Data, y * rowBytes, rowBytes);
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
            return output;
        }
    }

    internal sealed class GrayImage
    {
        public GrayImage(int width, int height)
        {
            Width = width;
            Height = height;
            Data = new byte[checked(width * height)];
        }

        public int Width;
        public int Height;
        public byte[] Data;

        public GrayImage CreateEdgeMap()
        {
            var edge = new GrayImage(Width, Height);
            if (Width < 3 || Height < 3)
            {
                return edge;
            }
            for (int y = 1; y < Height - 1; y++)
            {
                int row = y * Width;
                for (int x = 1; x < Width - 1; x++)
                {
                    int horizontal = Math.Abs(
                        Data[row + x + 1] - Data[row + x - 1]);
                    int vertical = Math.Abs(
                        Data[row + Width + x] - Data[row - Width + x]);
                    int diagonal = (
                        Math.Abs(Data[row + Width + x + 1] -
                                 Data[row - Width + x - 1]) +
                        Math.Abs(Data[row + Width + x - 1] -
                                 Data[row - Width + x + 1])) / 2;
                    int magnitude = horizontal + vertical + diagonal / 2;
                    edge.Data[row + x] = magnitude <= 16
                        ? (byte)0
                        : (byte)ImageMath.ClampInt((magnitude - 12) * 2, 0, 255);
                }
            }
            return edge;
        }
    }

    internal static class ImageMath
    {
        public static double Clamp(double value, double minimum, double maximum)
        {
            if (value < minimum) return minimum;
            if (value > maximum) return maximum;
            return value;
        }

        public static int ClampInt(int value, int minimum, int maximum)
        {
            if (value < minimum) return minimum;
            if (value > maximum) return maximum;
            return value;
        }

        public static int OtsuThreshold(byte[] gray)
        {
            if (gray == null || gray.Length == 0)
            {
                return 180;
            }
            long[] histogram = new long[256];
            long totalSum = 0;
            for (int i = 0; i < gray.Length; i++)
            {
                histogram[gray[i]]++;
                totalSum += gray[i];
            }

            long backgroundCount = 0;
            long backgroundSum = 0;
            double bestVariance = -1;
            int bestThreshold = 180;
            for (int threshold = 0; threshold < 256; threshold++)
            {
                backgroundCount += histogram[threshold];
                if (backgroundCount == 0)
                {
                    continue;
                }
                long foregroundCount = gray.Length - backgroundCount;
                if (foregroundCount == 0)
                {
                    break;
                }
                backgroundSum += threshold * histogram[threshold];
                double backgroundMean = backgroundSum / (double)backgroundCount;
                double foregroundMean =
                    (totalSum - backgroundSum) / (double)foregroundCount;
                double difference = backgroundMean - foregroundMean;
                double variance =
                    backgroundCount * (double)foregroundCount *
                    difference * difference;
                if (variance > bestVariance)
                {
                    bestVariance = variance;
                    bestThreshold = threshold;
                }
            }
            return bestThreshold;
        }

        public static bool[] CloseMask(
            bool[] source, int width, int height, int radius)
        {
            if (radius <= 0)
            {
                return (bool[])source.Clone();
            }
            bool[] dilated = new bool[source.Length];
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    bool value = false;
                    for (int dy = -radius; dy <= radius && !value; dy++)
                    {
                        int yy = y + dy;
                        if (yy < 0 || yy >= height)
                        {
                            continue;
                        }
                        int neighbourRow = yy * width;
                        for (int dx = -radius; dx <= radius; dx++)
                        {
                            int xx = x + dx;
                            if (xx >= 0 && xx < width &&
                                source[neighbourRow + xx])
                            {
                                value = true;
                                break;
                            }
                        }
                    }
                    dilated[row + x] = value;
                }
            }

            bool[] eroded = new bool[source.Length];
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    bool value = true;
                    for (int dy = -radius; dy <= radius && value; dy++)
                    {
                        int yy = y + dy;
                        if (yy < 0 || yy >= height)
                        {
                            value = false;
                            break;
                        }
                        int neighbourRow = yy * width;
                        for (int dx = -radius; dx <= radius; dx++)
                        {
                            int xx = x + dx;
                            if (xx < 0 || xx >= width ||
                                !dilated[neighbourRow + xx])
                            {
                                value = false;
                                break;
                            }
                        }
                    }
                    eroded[row + x] = value;
                }
            }
            return eroded;
        }

        public static bool[] CreateAdaptiveInkMask(
            byte[] gray, int width, int height)
        {
            int integralWidth = width + 1;
            long[] integral = new long[(width + 1) * (height + 1)];
            for (int y = 1; y <= height; y++)
            {
                long rowSum = 0;
                int sourceRow = (y - 1) * width;
                int integralRow = y * integralWidth;
                int previousIntegralRow = (y - 1) * integralWidth;
                for (int x = 1; x <= width; x++)
                {
                    rowSum += gray[sourceRow + x - 1];
                    integral[integralRow + x] =
                        integral[previousIntegralRow + x] + rowSum;
                }
            }

            int global = OtsuThreshold(gray);
            int hardDark = ClampInt(global - 10, 72, 142);
            int radius = ClampInt(Math.Min(width, height) / 35, 8, 28);
            bool[] ink = new bool[gray.Length];
            for (int y = 0; y < height; y++)
            {
                int top = Math.Max(0, y - radius);
                int bottom = Math.Min(height - 1, y + radius);
                for (int x = 0; x < width; x++)
                {
                    int left = Math.Max(0, x - radius);
                    int right = Math.Min(width - 1, x + radius);
                    long sum =
                        integral[(bottom + 1) * integralWidth + right + 1] -
                        integral[top * integralWidth + right + 1] -
                        integral[(bottom + 1) * integralWidth + left] +
                        integral[top * integralWidth + left];
                    int pixelCount = (right - left + 1) * (bottom - top + 1);
                    double localMean = sum / (double)Math.Max(1, pixelCount);
                    int value = gray[y * width + x];
                    ink[y * width + x] =
                        value <= hardDark ||
                        (value < 226 && value <= localMean - 13.5);
                }
            }
            return ink;
        }

        public static bool[] RemoveIsolatedPixels(
            bool[] source, int width, int height, int minimumNeighbours)
        {
            bool[] output = new bool[source.Length];
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    int index = row + x;
                    if (!source[index])
                    {
                        continue;
                    }
                    int neighbours = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int yy = y + dy;
                        if (yy < 0 || yy >= height)
                        {
                            continue;
                        }
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0)
                            {
                                continue;
                            }
                            int xx = x + dx;
                            if (xx >= 0 && xx < width &&
                                source[yy * width + xx])
                            {
                                neighbours++;
                            }
                        }
                    }
                    output[index] = neighbours >= minimumNeighbours;
                }
            }
            return output;
        }

        public static int[] SmoothProjection(int[] source, int radius)
        {
            int[] output = new int[source.Length];
            if (source.Length == 0)
            {
                return output;
            }
            long sum = 0;
            int left = 0;
            int right = -1;
            for (int i = 0; i < source.Length; i++)
            {
                int desiredLeft = Math.Max(0, i - radius);
                int desiredRight = Math.Min(source.Length - 1, i + radius);
                while (right < desiredRight)
                {
                    right++;
                    sum += source[right];
                }
                while (left < desiredLeft)
                {
                    sum -= source[left];
                    left++;
                }
                output[i] = (int)Math.Round(
                    sum / (double)Math.Max(1, desiredRight - desiredLeft + 1));
            }
            return output;
        }

        public static double Median(List<int> values)
        {
            if (values == null || values.Count == 0)
            {
                return 0;
            }
            int[] copy = values.ToArray();
            Array.Sort(copy);
            int middle = copy.Length / 2;
            if ((copy.Length & 1) == 1)
            {
                return copy[middle];
            }
            return (copy[middle - 1] + copy[middle]) * 0.5;
        }

        public static double PolygonArea(ImagePoint[] points)
        {
            if (points == null || points.Length < 3)
            {
                return 0;
            }
            double sum = 0;
            for (int i = 0; i < points.Length; i++)
            {
                ImagePoint current = points[i];
                ImagePoint next = points[(i + 1) % points.Length];
                sum += current.X * next.Y - next.X * current.Y;
            }
            return sum * 0.5;
        }

        public static double QuadrilateralQuality(ImagePoint[] corners)
        {
            if (corners == null || corners.Length != 4)
            {
                return 0;
            }
            double[] sides = new double[4];
            for (int i = 0; i < 4; i++)
            {
                double dx = corners[(i + 1) % 4].X - corners[i].X;
                double dy = corners[(i + 1) % 4].Y - corners[i].Y;
                sides[i] = Math.Sqrt(dx * dx + dy * dy);
            }
            double horizontalBalance =
                Math.Min(sides[0], sides[2]) / Math.Max(1.0, Math.Max(sides[0], sides[2]));
            double verticalBalance =
                Math.Min(sides[1], sides[3]) / Math.Max(1.0, Math.Max(sides[1], sides[3]));
            double convexity = IsConvex(corners) ? 1.0 : 0.0;
            return Clamp(
                horizontalBalance * 0.35 +
                verticalBalance * 0.35 +
                convexity * 0.30, 0, 1);
        }

        private static bool IsConvex(ImagePoint[] points)
        {
            double sign = 0;
            for (int i = 0; i < 4; i++)
            {
                ImagePoint a = points[i];
                ImagePoint b = points[(i + 1) % 4];
                ImagePoint c = points[(i + 2) % 4];
                double cross =
                    (b.X - a.X) * (c.Y - b.Y) -
                    (b.Y - a.Y) * (c.X - b.X);
                if (Math.Abs(cross) < 1e-8)
                {
                    continue;
                }
                if (sign == 0)
                {
                    sign = Math.Sign(cross);
                }
                else if (Math.Sign(cross) != Math.Sign(sign))
                {
                    return false;
                }
            }
            return sign != 0;
        }
    }
}
