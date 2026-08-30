using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;

namespace ExerciseMarkAnalyzer.Core
{
    public sealed class BatchPrintedRedMaskReport
    {
        public int CandidateImageCount { get; internal set; }
        public int SelectedSampleCount { get; internal set; }
        public int AcceptedSampleCount { get; internal set; }
        public int StablePixelCount { get; internal set; }
        public int Width { get; internal set; }
        public int Height { get; internal set; }
        public int MaximumSamples { get; internal set; }
        public double StableFraction { get; internal set; }
        public int DilationRadius { get; internal set; }
        public int ObservedComponentCount { get; internal set; }
        public int CandidatePrintedComponentCount { get; internal set; }
        public int RejectedComponentCount { get; internal set; }
        public int StableComponentCount { get; internal set; }
        public int ComponentClusterCount { get; internal set; }
        public int MaximumClusterPageHits { get; internal set; }
        public int ComponentMatchTolerancePixels { get; internal set; }
        public double FilledComponentThreshold { get; internal set; }
        public double BackgroundInkThreshold { get; internal set; }
    }

    /// <summary>
    /// Builds a conservative, page-sized mask for red pixels which are stable
    /// across a batch of already aligned pages. These pixels are normally
    /// preprinted coloured artwork rather than handwritten teacher marks.
    ///
    /// Images are opened one at a time. Memory stays bounded by a few
    /// page-sized buffers and does not grow with the number of batch images.
    /// </summary>
    public static class BatchPrintedRedMask
    {
        private const int DefaultMaximumSamples = 32;
        // Keep this deliberately conservative. Repeated teacher marks can
        // occur at similar positions; requiring 85% pixel-level agreement
        // makes it much less likely that such handwriting is erased.
        private const double DefaultStableFraction = 0.85;
        private const int DefaultDilationRadius = 1;
        private const int ComponentMatchTolerancePixels = 28;
        private const int BackgroundExpansionPixels = 6;
        private const int MinimumCandidateArea = 18;
        private const int MinimumStandaloneFilledArea = 180;
        private const double FilledComponentThreshold = 0.70;
        private const double BackgroundInkThreshold = 0.16;

        public static RedSuppressionMask Build(
            IList<string> alignedImagePaths,
            CancellationToken cancellationToken)
        {
            BatchPrintedRedMaskReport ignored;
            return Build(
                alignedImagePaths,
                DefaultMaximumSamples,
                DefaultStableFraction,
                DefaultDilationRadius,
                cancellationToken,
                out ignored);
        }

        public static RedSuppressionMask Build(
            IList<string> alignedImagePaths,
            int maximumSamples,
            double stableFraction,
            int dilationRadius,
            CancellationToken cancellationToken)
        {
            BatchPrintedRedMaskReport ignored;
            return Build(
                alignedImagePaths,
                maximumSamples,
                stableFraction,
                dilationRadius,
                cancellationToken,
                out ignored);
        }

        public static RedSuppressionMask Build(
            IList<string> alignedImagePaths,
            int maximumSamples,
            double stableFraction,
            int dilationRadius,
            CancellationToken cancellationToken,
            out BatchPrintedRedMaskReport report)
        {
            if (alignedImagePaths == null)
                throw new ArgumentNullException("alignedImagePaths");
            if (maximumSamples < 1)
                throw new ArgumentOutOfRangeException("maximumSamples");
            if (stableFraction <= 0.0 || stableFraction > 1.0)
                throw new ArgumentOutOfRangeException("stableFraction");
            if (dilationRadius < 0 || dilationRadius > 4)
                throw new ArgumentOutOfRangeException("dilationRadius");

            report = new BatchPrintedRedMaskReport
            {
                MaximumSamples = maximumSamples,
                StableFraction = stableFraction,
                DilationRadius = dilationRadius,
                ComponentMatchTolerancePixels =
                    ComponentMatchTolerancePixels,
                FilledComponentThreshold =
                    FilledComponentThreshold,
                BackgroundInkThreshold =
                    BackgroundInkThreshold
            };
            var candidates = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in alignedImagePaths)
            {
                if (!string.IsNullOrWhiteSpace(path) &&
                    seen.Add(path) &&
                    File.Exists(path))
                {
                    candidates.Add(path);
                }
            }
            report.CandidateImageCount = candidates.Count;
            if (candidates.Count < 3)
                return null;

            var samplePaths = SelectEvenlySpaced(
                candidates,
                Math.Min(maximumSamples, candidates.Count));
            report.SelectedSampleCount = samplePaths.Count;
            int pageWidth = 0;
            int pageHeight = 0;
            var acceptedPaths = new List<string>();
            var clusters = new List<ComponentCluster>();

            for (int sampleIndex = 0;
                 sampleIndex < samplePaths.Count;
                 sampleIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = samplePaths[sampleIndex];
                try
                {
                    using (var image = LoadBitmapUnlocked(path))
                    {
                        if (pageWidth == 0)
                        {
                            pageWidth = image.Width;
                            pageHeight = image.Height;
                        }
                        else if (image.Width != pageWidth ||
                                 image.Height != pageHeight)
                        {
                            // An aligned page must have the reference size.
                            // Ignore a stale or corrupt cache entry rather than
                            // distorting the coordinate-based consensus.
                            continue;
                        }

                        using (var pixels = PixelBuffer.FromBitmap(image))
                        {
                            var red = RedMaskExtractor.Extract(image);
                            var components = ExtractComponents(
                                red.GetMask(),
                                pageWidth,
                                pageHeight,
                                pixels);
                            report.ObservedComponentCount +=
                                components.Count;
                            foreach (var component in components)
                            {
                                if (!IsPrintedCandidate(component))
                                {
                                    report.RejectedComponentCount++;
                                    continue;
                                }
                                report.CandidatePrintedComponentCount++;
                                AddToBestCluster(
                                    clusters,
                                    component,
                                    sampleIndex);
                            }
                        }
                        acceptedPaths.Add(path);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (ArgumentException)
                {
                    // Invalid/corrupt cached bitmap: classification will later
                    // report the affected page as a processing failure.
                }
                catch (IOException)
                {
                    // A transiently unavailable cache entry must not abort all
                    // other pages or make their consensus invalid.
                }
                catch (System.Runtime.InteropServices.ExternalException)
                {
                    // GDI+ reports malformed image streams this way.
                }
            }

            report.AcceptedSampleCount = acceptedPaths.Count;
            report.Width = pageWidth;
            report.Height = pageHeight;
            if (acceptedPaths.Count < 3 || pageWidth < 1 || pageHeight < 1)
            {
                return null;
            }

            int requiredPages = Math.Max(
                3,
                (int)Math.Ceiling(
                    acceptedPaths.Count * stableFraction));
            report.ComponentClusterCount = clusters.Count;
            foreach (var cluster in clusters)
            {
                if (cluster.PageHits > report.MaximumClusterPageHits)
                {
                    report.MaximumClusterPageHits =
                        cluster.PageHits;
                }
            }
            var stableClusters = new List<ComponentCluster>();
            foreach (var cluster in clusters)
            {
                if (cluster.PageHits >= requiredPages)
                    stableClusters.Add(cluster);
            }
            report.StableComponentCount = stableClusters.Count;

            var stable = new byte[checked(pageWidth * pageHeight)];
            // A second sequential pass keeps only the pixels belonging to
            // stable, print-like component clusters. This avoids retaining
            // per-page masks while still creating a spatial envelope that
            // tolerates residual 2-5 px alignment drift.
            if (stableClusters.Count > 0)
            {
                foreach (var path in acceptedPaths)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using (var image = LoadBitmapUnlocked(path))
                    using (var pixels = PixelBuffer.FromBitmap(image))
                    {
                        var red = RedMaskExtractor.Extract(image);
                        var components = ExtractComponents(
                            red.GetMask(),
                            pageWidth,
                            pageHeight,
                            pixels);
                        AddStableComponentPixels(
                            components,
                            stableClusters,
                            stable,
                            pageWidth,
                            pageHeight,
                            dilationRadius);
                    }
                }
            }

            int stablePixelCount = 0;
            for (int index = 0; index < stable.Length; index++)
            {
                if (stable[index] != 0)
                    stablePixelCount++;
            }
            report.StablePixelCount = stablePixelCount;
            return new RedSuppressionMask(pageWidth, pageHeight, stable);
        }

        public static RedSuppressionMask BuildPageArtworkMask(
            Bitmap alignedImage,
            int dilationRadius,
            out BatchPrintedRedMaskReport report)
        {
            return BuildPageArtworkMask(
                alignedImage,
                null,
                dilationRadius,
                out report);
        }

        public static RedSuppressionMask BuildPageArtworkMask(
            Bitmap alignedImage,
            RedSuppressionMask batchMask,
            int dilationRadius,
            out BatchPrintedRedMaskReport report)
        {
            if (alignedImage == null)
                throw new ArgumentNullException("alignedImage");
            if (dilationRadius < 0 || dilationRadius > 4)
                throw new ArgumentOutOfRangeException("dilationRadius");

            int width = alignedImage.Width;
            int height = alignedImage.Height;
            report = new BatchPrintedRedMaskReport
            {
                CandidateImageCount = 1,
                SelectedSampleCount = 1,
                AcceptedSampleCount = 1,
                Width = width,
                Height = height,
                MaximumSamples = 1,
                StableFraction = 1.0,
                DilationRadius = dilationRadius,
                ComponentMatchTolerancePixels =
                    ComponentMatchTolerancePixels,
                FilledComponentThreshold =
                    FilledComponentThreshold,
                BackgroundInkThreshold =
                    BackgroundInkThreshold
            };

            var output = CreateBaseMaskPixels(
                batchMask,
                width,
                height);
            using (var pixels = PixelBuffer.FromBitmap(alignedImage))
            {
                var red = RedMaskExtractor.Extract(alignedImage);
                var components = ExtractComponents(
                    red.GetMask(),
                    width,
                    height,
                    pixels);
                report.ObservedComponentCount = components.Count;
                foreach (var component in components)
                {
                    if (!IsPrintedCandidate(component))
                    {
                        report.RejectedComponentCount++;
                        continue;
                    }
                    report.CandidatePrintedComponentCount++;
                    report.StableComponentCount++;
                    AddPixels(
                        component.Pixels,
                        output,
                        width,
                        height,
                        dilationRadius);
                }
            }

            int selectedPixels = 0;
            foreach (var value in output)
            {
                if (value != 0)
                    selectedPixels++;
            }
            report.StablePixelCount = selectedPixels;
            return new RedSuppressionMask(width, height, output);
        }

        private static byte[] CreateBaseMaskPixels(
            RedSuppressionMask batchMask,
            int width,
            int height)
        {
            if (batchMask == null)
                return new byte[checked(width * height)];
            if (batchMask.Width == width &&
                batchMask.Height == height)
            {
                return batchMask.CopyPixels();
            }

            var result = new byte[checked(width * height)];
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (batchMask.IsSuppressedAt(
                        x,
                        y,
                        width,
                        height,
                        0))
                    {
                        result[row + x] = 1;
                    }
                }
            }
            return result;
        }

        private static List<string> SelectEvenlySpaced(
            IList<string> candidates,
            int sampleCount)
        {
            var result = new List<string>(sampleCount);
            if (sampleCount >= candidates.Count)
            {
                result.AddRange(candidates);
                return result;
            }
            if (sampleCount == 1)
            {
                result.Add(candidates[candidates.Count / 2]);
                return result;
            }

            double interval = (candidates.Count - 1) /
                              (double)(sampleCount - 1);
            int previousIndex = -1;
            for (int sample = 0; sample < sampleCount; sample++)
            {
                int index = (int)Math.Round(
                    sample * interval,
                    MidpointRounding.AwayFromZero);
                index = Math.Max(previousIndex + 1, index);
                index = Math.Min(
                    candidates.Count - (sampleCount - sample),
                    index);
                result.Add(candidates[index]);
                previousIndex = index;
            }
            return result;
        }

        private static List<ComponentObservation> ExtractComponents(
            bool[] mask,
            int width,
            int height,
            PixelBuffer pixels)
        {
            var result = new List<ComponentObservation>();
            var visited = new bool[mask.Length];
            var queue = new int[mask.Length];
            for (int start = 0; start < mask.Length; start++)
            {
                if (!mask[start] || visited[start])
                    continue;

                int head = 0;
                int tail = 0;
                int left = width;
                int top = height;
                int right = -1;
                int bottom = -1;
                queue[tail++] = start;
                visited[start] = true;
                while (head < tail)
                {
                    int index = queue[head++];
                    int y = index / width;
                    int x = index - y * width;
                    if (x < left) left = x;
                    if (x > right) right = x;
                    if (y < top) top = y;
                    if (y > bottom) bottom = y;

                    for (int offsetY = -1; offsetY <= 1; offsetY++)
                    {
                        int neighbourY = y + offsetY;
                        if (neighbourY < 0 || neighbourY >= height)
                            continue;
                        for (int offsetX = -1; offsetX <= 1; offsetX++)
                        {
                            if (offsetX == 0 && offsetY == 0)
                                continue;
                            int neighbourX = x + offsetX;
                            if (neighbourX < 0 || neighbourX >= width)
                                continue;
                            int neighbour =
                                neighbourY * width + neighbourX;
                            if (mask[neighbour] && !visited[neighbour])
                            {
                                visited[neighbour] = true;
                                queue[tail++] = neighbour;
                            }
                        }
                    }
                }

                var componentPixels = new int[tail];
                Buffer.BlockCopy(
                    queue,
                    0,
                    componentPixels,
                    0,
                    tail * sizeof(int));
                int boxWidth = right - left + 1;
                int boxHeight = bottom - top + 1;
                result.Add(new ComponentObservation
                {
                    Pixels = componentPixels,
                    PageWidth = width,
                    Left = left,
                    Top = top,
                    Right = right,
                    Bottom = bottom,
                    CenterX = (left + right) * 0.5,
                    CenterY = (top + bottom) * 0.5,
                    Width = boxWidth,
                    Height = boxHeight,
                    Area = tail,
                    FillRatio = tail /
                        (double)Math.Max(1, boxWidth * boxHeight),
                    BackgroundInkDensity = MeasureBackgroundInk(
                        mask,
                        width,
                        height,
                        pixels,
                        left,
                        top,
                        right,
                        bottom)
                });
            }
            MarkQuestionMarkPairs(result);
            return result;
        }

        private static void MarkQuestionMarkPairs(
            IList<ComponentObservation> components)
        {
            foreach (var upper in components)
            {
                if (upper.Area < 30 || upper.Height < 12)
                    continue;
                foreach (var lower in components)
                {
                    if (ReferenceEquals(upper, lower))
                        continue;
                    int verticalGap = lower.Top - upper.Bottom;
                    if (verticalGap < 0 ||
                        verticalGap >
                            Math.Max(10, (int)Math.Round(
                                upper.Height * 0.45)))
                    {
                        continue;
                    }
                    if (lower.Area > upper.Area * 0.50 ||
                        lower.Width > upper.Width * 0.72 ||
                        lower.Height > upper.Height * 0.58)
                    {
                        continue;
                    }
                    double horizontalDistance = Math.Abs(
                        lower.CenterX - upper.CenterX);
                    if (horizontalDistance >
                        Math.Max(4.0, upper.Width * 0.38))
                    {
                        continue;
                    }

                    upper.IsQuestionMarkPart = true;
                    lower.IsQuestionMarkPart = true;
                }
            }
        }

        private static double MeasureBackgroundInk(
            bool[] redMask,
            int width,
            int height,
            PixelBuffer pixels,
            int componentLeft,
            int componentTop,
            int componentRight,
            int componentBottom)
        {
            int left = Math.Max(
                0,
                componentLeft - BackgroundExpansionPixels);
            int top = Math.Max(
                0,
                componentTop - BackgroundExpansionPixels);
            int right = Math.Min(
                width - 1,
                componentRight + BackgroundExpansionPixels);
            int bottom = Math.Min(
                height - 1,
                componentBottom + BackgroundExpansionPixels);
            var luminanceHistogram = new int[256];
            int backgroundPixels = 0;
            for (int y = top; y <= bottom; y++)
            {
                int row = y * width;
                int dataRow = row * 3;
                for (int x = left; x <= right; x++)
                {
                    int index = row + x;
                    if (redMask[index])
                        continue;
                    int pixel = dataRow + x * 3;
                    int blue = pixels.Data[pixel];
                    int green = pixels.Data[pixel + 1];
                    int red = pixels.Data[pixel + 2];
                    int luminance =
                        (red * 77 + green * 150 + blue * 29) >> 8;
                    luminanceHistogram[luminance]++;
                    backgroundPixels++;
                }
            }
            if (backgroundPixels == 0)
                return 0.0;

            int percentileTarget = Math.Max(
                1,
                (int)Math.Ceiling(backgroundPixels * 0.80));
            int accumulated = 0;
            int localBackground = 255;
            for (int luminance = 0;
                 luminance < luminanceHistogram.Length;
                 luminance++)
            {
                accumulated += luminanceHistogram[luminance];
                if (accumulated >= percentileTarget)
                {
                    localBackground = luminance;
                    break;
                }
            }

            int darkLineThreshold = Math.Max(
                0,
                localBackground - 30);
            int inkPixels = 0;
            for (int y = top; y <= bottom; y++)
            {
                int row = y * width;
                int dataRow = row * 3;
                for (int x = left; x <= right; x++)
                {
                    int index = row + x;
                    if (redMask[index])
                        continue;
                    int pixel = dataRow + x * 3;
                    int blue = pixels.Data[pixel];
                    int green = pixels.Data[pixel + 1];
                    int red = pixels.Data[pixel + 2];
                    int maximum = Math.Max(
                        red,
                        Math.Max(green, blue));
                    int minimum = Math.Min(
                        red,
                        Math.Min(green, blue));
                    int luminance =
                        (red * 77 + green * 150 + blue * 29) >> 8;
                    bool isLocalDarkLine =
                        luminance < darkLineThreshold;
                    bool isColouredArtwork =
                        maximum - minimum > 38 &&
                        luminance < 242;
                    if (isLocalDarkLine || isColouredArtwork)
                        inkPixels++;
                }
            }
            return inkPixels /
                (double)Math.Max(1, backgroundPixels);
        }

        private static bool IsPrintedCandidate(
            ComponentObservation component)
        {
            if (component.Area < MinimumCandidateArea)
                return false;
            if (LooksLikeTeacherGeometry(component))
                return false;

            // Filled blocks on otherwise white paper are typical printed
            // colour artwork. Requiring a substantial area protects the dot
            // of a handwritten question mark and other small pen blobs.
            bool isFilledColourBlock =
                component.Area >= MinimumStandaloneFilledArea &&
                component.FillRatio >= FilledComponentThreshold;

            // Thin red details such as a scale needle are also printed when
            // embedded in dense black/coloured illustration. A teacher's
            // cross, tick, circle or question mark on white paper has a very
            // low surrounding-ink density and is rejected here even if all
            // 32 teachers' marks happen to occupy identical coordinates.
            bool isEmbeddedInIllustration =
                component.BackgroundInkDensity >=
                    BackgroundInkThreshold;

            return isFilledColourBlock || isEmbeddedInIllustration;
        }

        private static bool LooksLikeTeacherGeometry(
            ComponentObservation component)
        {
            // A thin stroke is always safer to retain. This intentionally
            // leaves an occasional printed scale needle for manual review
            // rather than erasing a repeated half-tick or error stroke.
            if (component.FillRatio <= 0.35)
                return true;
            if (component.IsQuestionMarkPart)
                return true;

            var localMask = new bool[
                checked(component.Width * component.Height)];
            foreach (var sourceIndex in component.Pixels)
            {
                int sourceY = sourceIndex / component.PageWidth;
                int sourceX =
                    sourceIndex - sourceY * component.PageWidth;
                int localX = sourceX - component.Left;
                int localY = sourceY - component.Top;
                localMask[localY * component.Width + localX] = true;
            }
            var mask = new RedMaskResult(
                component.Width,
                component.Height,
                localMask,
                component.Area,
                component.Area,
                0,
                1,
                new Rectangle(
                    0,
                    0,
                    component.Width,
                    component.Height),
                false);
            var classification = MarkClassifier.Classify(mask);
            bool isCompactStandaloneQuestionMark =
                classification.MarkKind == RedMarkKind.QuestionMark &&
                component.Area <= 300 &&
                component.Width <= 20 &&
                component.Height <= 31;
            return
                isCompactStandaloneQuestionMark ||
                classification.MarkKind == RedMarkKind.Tick ||
                classification.MarkKind == RedMarkKind.Cross ||
                classification.MarkKind == RedMarkKind.Circle ||
                classification.MarkKind == RedMarkKind.DoubleCircle ||
                classification.MarkKind ==
                    RedMarkKind.CorrectAnnotation;
        }

        private static void AddToBestCluster(
            IList<ComponentCluster> clusters,
            ComponentObservation component,
            int sampleIndex)
        {
            ComponentCluster best = null;
            double bestScore = Double.MaxValue;
            foreach (var cluster in clusters)
            {
                if (cluster.LastSampleIndex == sampleIndex)
                    continue;
                double score;
                if (TryGetMatchScore(cluster, component, out score) &&
                    score < bestScore)
                {
                    best = cluster;
                    bestScore = score;
                }
            }
            if (best == null)
            {
                best = new ComponentCluster();
                clusters.Add(best);
            }
            best.Add(component, sampleIndex);
        }

        private static bool TryGetMatchScore(
            ComponentCluster cluster,
            ComponentObservation component,
            out double score)
        {
            double widthRatio = Math.Max(
                cluster.AverageWidth,
                component.Width) /
                Math.Max(
                    1.0,
                    Math.Min(
                        cluster.AverageWidth,
                        component.Width));
            double heightRatio = Math.Max(
                cluster.AverageHeight,
                component.Height) /
                Math.Max(
                    1.0,
                    Math.Min(
                        cluster.AverageHeight,
                        component.Height));
            if (widthRatio > 2.4 || heightRatio > 2.4)
            {
                score = Double.MaxValue;
                return false;
            }

            double maximumDimension = Math.Max(
                Math.Max(
                    cluster.AverageWidth,
                    cluster.AverageHeight),
                Math.Max(component.Width, component.Height));
            double tolerance =
                ComponentMatchTolerancePixels +
                maximumDimension * 0.20;
            double deltaX = component.CenterX -
                            cluster.AverageCenterX;
            double deltaY = component.CenterY -
                            cluster.AverageCenterY;
            double distance = Math.Sqrt(
                deltaX * deltaX + deltaY * deltaY);
            if (distance > tolerance)
            {
                score = Double.MaxValue;
                return false;
            }

            score =
                distance / Math.Max(1.0, tolerance) +
                Math.Abs(Math.Log(widthRatio)) * 0.35 +
                Math.Abs(Math.Log(heightRatio)) * 0.35;
            return true;
        }

        private static void AddStableComponentPixels(
            IList<ComponentObservation> components,
            IList<ComponentCluster> stableClusters,
            byte[] output,
            int width,
            int height,
            int dilationRadius)
        {
            var usedClusters = new HashSet<ComponentCluster>();
            foreach (var component in components)
            {
                if (!IsPrintedCandidate(component))
                    continue;
                ComponentCluster best = null;
                double bestScore = Double.MaxValue;
                foreach (var cluster in stableClusters)
                {
                    if (usedClusters.Contains(cluster))
                        continue;
                    double score;
                    if (TryGetMatchScore(cluster, component, out score) &&
                        score < bestScore)
                    {
                        best = cluster;
                        bestScore = score;
                    }
                }
                if (best == null)
                    continue;
                usedClusters.Add(best);
                AddPixels(
                    component.Pixels,
                    output,
                    width,
                    height,
                    dilationRadius);
            }
        }

        private static void AddPixels(
            int[] pixels,
            byte[] output,
            int width,
            int height,
            int radius)
        {
            foreach (var index in pixels)
            {
                int y = index / width;
                int x = index - y * width;
                int top = Math.Max(0, y - radius);
                int bottom = Math.Min(height - 1, y + radius);
                int left = Math.Max(0, x - radius);
                int right = Math.Min(width - 1, x + radius);
                for (int outputY = top; outputY <= bottom; outputY++)
                {
                    int row = outputY * width;
                    for (int outputX = left;
                         outputX <= right;
                         outputX++)
                    {
                        output[row + outputX] = 1;
                    }
                }
            }
        }

        private sealed class ComponentObservation
        {
            public int[] Pixels;
            public int PageWidth;
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
            public double CenterX;
            public double CenterY;
            public int Width;
            public int Height;
            public int Area;
            public double FillRatio;
            public double BackgroundInkDensity;
            public bool IsQuestionMarkPart;
        }

        private sealed class ComponentCluster
        {
            private double _centerXTotal;
            private double _centerYTotal;
            private double _widthTotal;
            private double _heightTotal;

            public int PageHits { get; private set; }
            public int LastSampleIndex { get; private set; }
            public double AverageCenterX
            {
                get
                {
                    return _centerXTotal /
                        Math.Max(1, PageHits);
                }
            }
            public double AverageCenterY
            {
                get
                {
                    return _centerYTotal /
                        Math.Max(1, PageHits);
                }
            }
            public double AverageWidth
            {
                get
                {
                    return _widthTotal /
                        Math.Max(1, PageHits);
                }
            }
            public double AverageHeight
            {
                get
                {
                    return _heightTotal /
                        Math.Max(1, PageHits);
                }
            }

            public void Add(
                ComponentObservation component,
                int sampleIndex)
            {
                _centerXTotal += component.CenterX;
                _centerYTotal += component.CenterY;
                _widthTotal += component.Width;
                _heightTotal += component.Height;
                PageHits++;
                LastSampleIndex = sampleIndex;
            }
        }

        private static Bitmap LoadBitmapUnlocked(string path)
        {
            using (var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete))
            using (var source = Image.FromStream(
                stream,
                true,
                true))
            {
                return new Bitmap(source);
            }
        }
    }
}
