using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ExerciseMarkAnalyzer.Core
{
    public enum QuestionAnchorLevel
    {
        Primary = 1,
        Secondary = 2
    }

    public enum QuestionAnchorSource
    {
        Ocr = 1,
        ColoredCircle = 2,
        LayoutFallback = 3,
        Merged = 4
    }

    /// <summary>
    /// One numbered question anchor. AnchorBounds covers the printed number.
    /// Bounds is a non-overlapping leaf region: a primary ends at its first
    /// child (or next primary), and a child ends at its next sibling.
    /// </summary>
    public sealed class QuestionAnchor
    {
        public QuestionAnchor()
        {
            Label = String.Empty;
            LocalLabel = String.Empty;
            RawText = String.Empty;
        }

        public string Label { get; internal set; }
        public string LocalLabel { get; internal set; }
        public QuestionAnchorLevel Level { get; internal set; }
        public NormalizedRectangle AnchorBounds { get; internal set; }
        public NormalizedRectangle Bounds { get; internal set; }
        public double Confidence { get; internal set; }
        public QuestionAnchorSource Source { get; internal set; }
        public string RawText { get; internal set; }
    }

    public sealed class QuestionAnchorDetectionResult
    {
        public QuestionAnchorDetectionResult()
        {
            Anchors = new List<QuestionAnchor>();
            Message = String.Empty;
            OcrLanguageTag = String.Empty;
        }

        public List<QuestionAnchor> Anchors { get; internal set; }
        public bool OcrAvailable { get; internal set; }
        public bool UsedLayoutFallback { get; internal set; }
        public string OcrLanguageTag { get; internal set; }
        public string Message { get; internal set; }
    }

    /// <summary>
    /// Detects numbered question anchors. Windows.Media.Ocr supplies normal
    /// black text and parenthesized sub-question numbers. Saturated blue or
    /// purple circles in the left margin are detected geometrically because
    /// Windows OCR commonly reads their reversed white digits as "." or "0".
    /// </summary>
    public static class QuestionAnchorDetector
    {
        private const uint PreferredOcrInputDimension = 2600;

        private static readonly Regex ParenthesizedNumber = new Regex(
            @"^[（\(〔【［]\s*([0-9]{1,2})\s*[）\)〕】］]",
            RegexOptions.CultureInvariant);
        private static readonly Regex RelaxedParenthesizedNumber = new Regex(
            @"^(?:[（\(〔【［]\s*([0-9]{1,2})|([0-9]{1,2})\s*[）\)〕】］])",
            RegexOptions.CultureInvariant);
        private static readonly Regex ArabicWithSeparator = new Regex(
            @"^([0-9]{1,3})([、]|[\.．](?![0-9]))",
            RegexOptions.CultureInvariant);
        private static readonly Regex ChineseWithSeparator = new Regex(
            @"^([一二三四五六七八九十百]{1,4})[、\.．。]",
            RegexOptions.CultureInvariant);

        public static QuestionAnchorDetectionResult Detect(Bitmap image)
        {
            if (image == null)
            {
                throw new ArgumentNullException("image");
            }
            var candidates = DetectColoredPrimaryAnchors(image);
            var secondary = DetectSecondaryLayoutFallback(image, candidates);
            return BuildResult(
                image.Width,
                image.Height,
                candidates,
                secondary,
                false,
                String.Empty,
                true,
                "未调用 OCR；已使用彩色题号与版面顺序回退。");
        }

        public static Task<QuestionAnchorDetectionResult> DetectAsync(
            string imagePath)
        {
            return DetectAsync(imagePath, CancellationToken.None);
        }

        public static async Task<QuestionAnchorDetectionResult> DetectAsync(
            string imagePath,
            CancellationToken cancellationToken)
        {
            if (String.IsNullOrWhiteSpace(imagePath))
            {
                throw new ArgumentException("图像路径不能为空。", "imagePath");
            }
            string fullPath = Path.GetFullPath(imagePath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("找不到题目图像。", fullPath);
            }

            using (Bitmap image = LoadBitmapUnlocked(fullPath))
            {
                List<AnchorCandidate> primary =
                    DetectColoredPrimaryAnchors(image);
                var secondary = new List<AnchorCandidate>();
                bool ocrAvailable = false;
                string languageTag = String.Empty;
                string ocrMessage = String.Empty;

                try
                {
                    OcrEngine engine = TryCreateChineseOcrEngine(
                        out languageTag);
                    if (engine != null)
                    {
                        ocrAvailable = true;
                        List<OcrLineBox> lines = await RecognizeAsync(
                                engine,
                                fullPath,
                                cancellationToken)
                            .ConfigureAwait(false);
                        ParseOcrAnchors(
                            lines,
                            image.Width,
                            image.Height,
                            primary,
                            secondary);
                        ocrMessage = "已结合 Windows 离线 OCR 与彩色题号定位。";
                    }
                    else
                    {
                        ocrMessage = "未安装可用的中文 OCR 语言包。";
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    ocrMessage = "Windows OCR 不可用：" + exception.Message;
                }

                bool usedFallback = false;
                if (secondary.Count == 0)
                {
                    secondary.AddRange(
                        DetectSecondaryLayoutFallback(image, primary));
                    usedFallback = true;
                }
                if (!ocrAvailable)
                {
                    usedFallback = true;
                }

                return BuildResult(
                    image.Width,
                    image.Height,
                    primary,
                    secondary,
                    ocrAvailable,
                    languageTag,
                    usedFallback,
                    ocrMessage);
            }
        }

        private static Bitmap LoadBitmapUnlocked(string path)
        {
            using (var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite))
            using (Image image = Image.FromStream(stream, true, true))
            {
                return new Bitmap(image);
            }
        }

        private static OcrEngine TryCreateChineseOcrEngine(
            out string languageTag)
        {
            languageTag = String.Empty;
            foreach (Language language in OcrEngine.AvailableRecognizerLanguages)
            {
                if (language != null &&
                    language.LanguageTag.StartsWith(
                        "zh-Hans",
                        StringComparison.OrdinalIgnoreCase))
                {
                    OcrEngine engine = OcrEngine.TryCreateFromLanguage(language);
                    if (engine != null)
                    {
                        languageTag = language.LanguageTag;
                        return engine;
                    }
                }
            }
            return null;
        }

        private static async Task<List<OcrLineBox>> RecognizeAsync(
            OcrEngine engine,
            string imagePath,
            CancellationToken cancellationToken)
        {
            StorageFile file = await AwaitOperationAsync(
                    StorageFile.GetFileFromPathAsync(imagePath),
                    cancellationToken)
                .ConfigureAwait(false);
            using (IRandomAccessStream stream = await AwaitOperationAsync(
                    file.OpenAsync(FileAccessMode.Read),
                    cancellationToken)
                .ConfigureAwait(false))
            {
                BitmapDecoder decoder = await AwaitOperationAsync(
                        BitmapDecoder.CreateAsync(stream),
                        cancellationToken)
                    .ConfigureAwait(false);
                uint sourceWidth = decoder.PixelWidth;
                uint sourceHeight = decoder.PixelHeight;
                uint maximumDimension = Math.Max(
                    sourceWidth, sourceHeight);
                uint engineLimit = OcrEngine.MaxImageDimension;
                uint ocrLimit = engineLimit == 0
                    ? PreferredOcrInputDimension
                    : Math.Min(
                        engineLimit,
                        PreferredOcrInputDimension);
                SoftwareBitmap decodedBitmap;
                if (ocrLimit > 0 && maximumDimension > ocrLimit)
                {
                    double scale = ocrLimit /
                                   (double)maximumDimension;
                    uint scaledWidth = Math.Max(
                        1U,
                        (uint)Math.Floor(sourceWidth * scale));
                    uint scaledHeight = Math.Max(
                        1U,
                        (uint)Math.Floor(sourceHeight * scale));
                    var transform = new BitmapTransform
                    {
                        ScaledWidth = scaledWidth,
                        ScaledHeight = scaledHeight,
                        InterpolationMode = BitmapInterpolationMode.Fant
                    };
                    decodedBitmap = await AwaitOperationAsync(
                            decoder.GetSoftwareBitmapAsync(
                                BitmapPixelFormat.Bgra8,
                                BitmapAlphaMode.Premultiplied,
                                transform,
                                ExifOrientationMode.IgnoreExifOrientation,
                                ColorManagementMode.DoNotColorManage),
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    decodedBitmap = await AwaitOperationAsync(
                            decoder.GetSoftwareBitmapAsync(
                                BitmapPixelFormat.Bgra8,
                                BitmapAlphaMode.Premultiplied),
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                using (SoftwareBitmap bitmap = decodedBitmap)
                {
                    double coordinateScaleX = sourceWidth /
                        (double)Math.Max(1, bitmap.PixelWidth);
                    double coordinateScaleY = sourceHeight /
                        (double)Math.Max(1, bitmap.PixelHeight);
                    OcrResult result = await AwaitOperationAsync(
                            engine.RecognizeAsync(bitmap),
                            cancellationToken)
                        .ConfigureAwait(false);
                    var lines = new List<OcrLineBox>();
                    foreach (OcrLine line in result.Lines)
                    {
                        var item = new OcrLineBox();
                        foreach (OcrWord word in line.Words)
                        {
                            Windows.Foundation.Rect rect = word.BoundingRect;
                            item.Words.Add(new OcrWordBox
                            {
                                Text = word.Text ?? String.Empty,
                                Bounds = new RectangleF(
                                    (float)(rect.X *
                                            coordinateScaleX),
                                    (float)(rect.Y *
                                            coordinateScaleY),
                                    (float)(rect.Width *
                                            coordinateScaleX),
                                    (float)(rect.Height *
                                            coordinateScaleY))
                            });
                        }
                        if (item.Words.Count > 0)
                        {
                            lines.Add(item);
                        }
                    }
                    return lines;
                }
            }
        }

        private static Task<T> AwaitOperationAsync<T>(
            IAsyncOperation<T> operation,
            CancellationToken cancellationToken)
        {
            if (operation == null)
            {
                throw new ArgumentNullException("operation");
            }
            var completion = new TaskCompletionSource<T>();
            CancellationTokenRegistration registration =
                cancellationToken.Register(delegate
                {
                    try
                    {
                        operation.Cancel();
                    }
                    catch
                    {
                    }
                });
            operation.Completed = delegate(
                IAsyncOperation<T> asyncOperation,
                AsyncStatus status)
            {
                registration.Dispose();
                try
                {
                    if (status == AsyncStatus.Completed)
                    {
                        completion.TrySetResult(asyncOperation.GetResults());
                    }
                    else if (status == AsyncStatus.Canceled)
                    {
                        completion.TrySetCanceled();
                    }
                    else
                    {
                        completion.TrySetException(
                            asyncOperation.ErrorCode ??
                            new InvalidOperationException(
                                "Windows OCR 异步操作失败。"));
                    }
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
            };
            return completion.Task;
        }

        private static void ParseOcrAnchors(
            IList<OcrLineBox> lines,
            int imageWidth,
            int imageHeight,
            IList<AnchorCandidate> primary,
            IList<AnchorCandidate> secondary)
        {
            for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
            {
                OcrLineBox line = lines[lineIndex];
                line.Words.Sort(delegate(OcrWordBox left, OcrWordBox right)
                {
                    return left.Bounds.Left.CompareTo(right.Bounds.Left);
                });
                if (line.Words.Count == 0 ||
                    line.Words[0].Bounds.Left > imageWidth * 0.28)
                {
                    continue;
                }

                string compact = line.GetCompactText();
                Match parenthesized = ParenthesizedNumber.Match(compact);
                Match relaxedParenthesized =
                    parenthesized.Success
                    ? parenthesized
                    : RelaxedParenthesizedNumber.Match(compact);
                if (relaxedParenthesized.Success)
                {
                    string localLabel =
                        relaxedParenthesized.Groups[1].Success
                        ? relaxedParenthesized.Groups[1].Value
                        : relaxedParenthesized.Groups[2].Value;
                    secondary.Add(new AnchorCandidate
                    {
                        Level = QuestionAnchorLevel.Secondary,
                        LocalLabel = localLabel,
                        Bounds = GetLeadingBounds(line.Words, 3),
                        Confidence = parenthesized.Success ? 0.95 : 0.89,
                        Source = QuestionAnchorSource.Ocr,
                        RawText = compact
                    });
                    continue;
                }

                Match arabic = ArabicWithSeparator.Match(compact);
                Match chinese = ChineseWithSeparator.Match(compact);
                Match numberMatch = arabic.Success ? arabic : chinese;
                if (!numberMatch.Success)
                {
                    continue;
                }

                bool indented = line.Words[0].Bounds.Left > imageWidth * 0.085;
                bool dotSeparator = arabic.Success &&
                    (arabic.Groups[2].Value == "." ||
                     arabic.Groups[2].Value == "．");
                if (arabic.Success && dotSeparator && indented)
                {
                    secondary.Add(new AnchorCandidate
                    {
                        Level = QuestionAnchorLevel.Secondary,
                        LocalLabel = numberMatch.Groups[1].Value,
                        Bounds = GetLeadingBounds(line.Words, 2),
                        Confidence = 0.83,
                        Source = QuestionAnchorSource.Ocr,
                        RawText = compact
                    });
                }
                else
                {
                    AddOrMergePrimary(
                        primary,
                        new AnchorCandidate
                        {
                            Level = QuestionAnchorLevel.Primary,
                            LocalLabel = numberMatch.Groups[1].Value,
                            Bounds = GetLeadingBounds(line.Words, 2),
                            Confidence = 0.92,
                            Source = QuestionAnchorSource.Ocr,
                            RawText = compact
                        });
                }
            }
        }

        private static RectangleF GetLeadingBounds(
            IList<OcrWordBox> words, int maximumWords)
        {
            RectangleF bounds = words[0].Bounds;
            int count = Math.Min(maximumWords, words.Count);
            float maximumRight = words[0].Bounds.Left +
                                 Math.Max(42, words[0].Bounds.Height * 3.2f);
            for (int index = 1; index < count; index++)
            {
                if (words[index].Bounds.Left > maximumRight)
                {
                    break;
                }
                bounds = RectangleF.Union(bounds, words[index].Bounds);
            }
            return bounds;
        }

        private static void AddOrMergePrimary(
            IList<AnchorCandidate> primary, AnchorCandidate candidate)
        {
            for (int index = 0; index < primary.Count; index++)
            {
                AnchorCandidate existing = primary[index];
                double verticalDistance = Math.Abs(
                    CenterY(existing.Bounds) - CenterY(candidate.Bounds));
                if (verticalDistance <= Math.Max(
                    existing.Bounds.Height,
                    candidate.Bounds.Height) * 1.25)
                {
                    if (String.IsNullOrEmpty(existing.LocalLabel) &&
                        !String.IsNullOrEmpty(candidate.LocalLabel))
                    {
                        existing.LocalLabel = candidate.LocalLabel;
                    }
                    existing.Confidence = Math.Max(
                        existing.Confidence, candidate.Confidence);
                    existing.Source = QuestionAnchorSource.Merged;
                    existing.RawText =
                        existing.RawText + " | " + candidate.RawText;
                    primary[index] = existing;
                    return;
                }
            }
            primary.Add(candidate);
        }

        private static List<AnchorCandidate> DetectColoredPrimaryAnchors(
            Bitmap image)
        {
            var result = new List<AnchorCandidate>();
            using (PixelBuffer buffer = PixelBuffer.FromBitmap(image))
            {
                int width = buffer.Width;
                int height = buffer.Height;
                int xLimit = Math.Min(
                    width,
                    Math.Max(1, (int)Math.Ceiling(width * 0.22)));
                byte[] mask = new byte[checked(width * height)];
                for (int y = 0; y < height; y++)
                {
                    int pixelRow = y * width * 3;
                    int maskRow = y * width;
                    for (int x = 0; x < xLimit; x++)
                    {
                        int offset = pixelRow + x * 3;
                        int blue = buffer.Data[offset];
                        int green = buffer.Data[offset + 1];
                        int red = buffer.Data[offset + 2];
                        if (IsBluePurpleInk(red, green, blue))
                        {
                            mask[maskRow + x] = 1;
                        }
                    }
                }

                int[] queue = new int[checked(width * height)];
                int minimumWidth = Math.Max(7, (int)Math.Round(width * 0.012));
                int minimumHeight = Math.Max(
                    7, (int)Math.Round(height * 0.006));
                int maximumWidth = Math.Max(
                    28, (int)Math.Round(width * 0.075));
                int maximumHeight = Math.Max(
                    30, (int)Math.Round(height * 0.035));
                int minimumArea = Math.Max(
                    34,
                    (int)Math.Round(
                        minimumWidth * minimumHeight * 0.62));

                for (int y = 0; y < height; y++)
                {
                    int row = y * width;
                    for (int x = 0; x < xLimit; x++)
                    {
                        int seed = row + x;
                        if (mask[seed] == 0)
                        {
                            continue;
                        }

                        int head = 0;
                        int tail = 0;
                        queue[tail++] = seed;
                        mask[seed] = 0;
                        int left = x;
                        int right = x;
                        int top = y;
                        int bottom = y;
                        int area = 0;
                        while (head < tail)
                        {
                            int current = queue[head++];
                            int currentY = current / width;
                            int currentX = current - currentY * width;
                            area++;
                            if (currentX < left) left = currentX;
                            if (currentX > right) right = currentX;
                            if (currentY < top) top = currentY;
                            if (currentY > bottom) bottom = currentY;

                            int startY = Math.Max(0, currentY - 1);
                            int endY = Math.Min(height - 1, currentY + 1);
                            int startX = Math.Max(0, currentX - 1);
                            int endX = Math.Min(xLimit - 1, currentX + 1);
                            for (int nextY = startY;
                                 nextY <= endY;
                                 nextY++)
                            {
                                int nextRow = nextY * width;
                                for (int nextX = startX;
                                     nextX <= endX;
                                     nextX++)
                                {
                                    int next = nextRow + nextX;
                                    if (mask[next] != 0)
                                    {
                                        mask[next] = 0;
                                        queue[tail++] = next;
                                    }
                                }
                            }
                        }

                        int componentWidth = right - left + 1;
                        int componentHeight = bottom - top + 1;
                        if (area < minimumArea ||
                            componentWidth < minimumWidth ||
                            componentHeight < minimumHeight ||
                            componentWidth > maximumWidth ||
                            componentHeight > maximumHeight)
                        {
                            continue;
                        }
                        double aspect = componentWidth /
                                        (double)componentHeight;
                        double density = area /
                                         (double)(componentWidth *
                                                  componentHeight);
                        if (aspect < 0.58 ||
                            aspect > 1.65 ||
                            density < 0.50)
                        {
                            continue;
                        }

                        Rectangle bounds = Rectangle.FromLTRB(
                            left,
                            top,
                            right + 1,
                            bottom + 1);
                        double labelConfidence;
                        string label = RecognizeReversedCircleNumber(
                            buffer,
                            bounds,
                            out labelConfidence);
                        result.Add(new AnchorCandidate
                        {
                            Level = QuestionAnchorLevel.Primary,
                            LocalLabel = label,
                            Bounds = bounds,
                            Confidence = String.IsNullOrEmpty(label)
                                ? 0.78
                                : labelConfidence,
                            Source = QuestionAnchorSource.ColoredCircle,
                            RawText = (String.IsNullOrEmpty(label)
                                ? "colored-circle"
                                : "colored-circle:" + label) +
                                ";fill=" +
                                density.ToString(
                                    "0.00",
                                    System.Globalization.CultureInfo
                                        .InvariantCulture)
                        });
                    }
                }
            }

            result.Sort(CompareCandidatePosition);
            var deduplicated = new List<AnchorCandidate>();
            for (int index = 0; index < result.Count; index++)
            {
                AnchorCandidate candidate = result[index];
                if (deduplicated.Count == 0)
                {
                    deduplicated.Add(candidate);
                    continue;
                }
                AnchorCandidate previous =
                    deduplicated[deduplicated.Count - 1];
                double tolerance = Math.Max(
                    previous.Bounds.Height,
                    candidate.Bounds.Height) * 0.75;
                if (Math.Abs(
                        CenterY(previous.Bounds) -
                        CenterY(candidate.Bounds)) <= tolerance)
                {
                    if (candidate.Confidence > previous.Confidence)
                    {
                        deduplicated[deduplicated.Count - 1] = candidate;
                    }
                }
                else
                {
                    deduplicated.Add(candidate);
                }
            }
            return deduplicated;
        }

        private static bool IsBluePurpleInk(
            int red, int green, int blue)
        {
            int maximum = Math.Max(red, Math.Max(green, blue));
            int minimum = Math.Min(red, Math.Min(green, blue));
            return blue >= 68 &&
                   blue - green >= 11 &&
                   blue - red >= 3 &&
                   maximum - minimum >= 24;
        }

        private static string RecognizeReversedCircleNumber(
            PixelBuffer buffer,
            Rectangle bounds,
            out double confidence)
        {
            confidence = 0.0;
            int width = bounds.Width;
            int height = bounds.Height;
            bool[] glyph = new bool[checked(width * height)];
            double centerX = (width - 1) * 0.5;
            double centerY = (height - 1) * 0.5;
            double radiusX = Math.Max(1.0, width * 0.5);
            double radiusY = Math.Max(1.0, height * 0.5);
            for (int y = 0; y < height; y++)
            {
                int sourceY = bounds.Top + y;
                int sourceRow = sourceY * buffer.Width * 3;
                int targetRow = y * width;
                double normalizedY = (y - centerY) / radiusY;
                for (int x = 0; x < width; x++)
                {
                    double normalizedX = (x - centerX) / radiusX;
                    if (normalizedX * normalizedX +
                        normalizedY * normalizedY > 0.73)
                    {
                        continue;
                    }
                    int offset = sourceRow + (bounds.Left + x) * 3;
                    int blue = buffer.Data[offset];
                    int green = buffer.Data[offset + 1];
                    int red = buffer.Data[offset + 2];
                    int maximum = Math.Max(red, Math.Max(green, blue));
                    int minimum = Math.Min(red, Math.Min(green, blue));
                    if (minimum >= 150 &&
                        maximum - minimum <= 58)
                    {
                        glyph[targetRow + x] = true;
                    }
                }
            }

            List<BinaryComponent> components = FindBinaryComponents(
                glyph, width, height, true);
            int totalArea = 0;
            for (int index = 0; index < components.Count; index++)
            {
                totalArea += components[index].Area;
            }
            int minimumComponentArea = Math.Max(
                2, (int)Math.Round(totalArea * 0.045));
            var meaningful = new List<BinaryComponent>();
            for (int index = 0; index < components.Count; index++)
            {
                if (components[index].Area >= minimumComponentArea)
                {
                    meaningful.Add(components[index]);
                }
            }
            if (meaningful.Count == 0)
            {
                return String.Empty;
            }

            Rectangle glyphBounds = meaningful[0].Bounds;
            int meaningfulArea = meaningful[0].Area;
            for (int index = 1; index < meaningful.Count; index++)
            {
                glyphBounds = Rectangle.Union(
                    glyphBounds, meaningful[index].Bounds);
                meaningfulArea += meaningful[index].Area;
            }
            if (meaningfulArea < Math.Max(5, bounds.Width / 3))
            {
                return String.Empty;
            }

            int holes = CountEnclosedHoles(
                glyph,
                width,
                height,
                glyphBounds);
            if (holes >= 2)
            {
                confidence = 0.97;
                return "8";
            }

            meaningful.Sort(delegate(
                BinaryComponent left, BinaryComponent right)
            {
                return left.Bounds.Left.CompareTo(right.Bounds.Left);
            });
            if (meaningful.Count == 2 &&
                holes >= 1 &&
                meaningful[0].Bounds.Right <=
                    meaningful[1].Bounds.Left + 1 &&
                meaningful[0].Bounds.Width <
                    meaningful[1].Bounds.Width * 0.85)
            {
                confidence = 0.98;
                return "10";
            }

            return String.Empty;
        }

        private static List<AnchorCandidate>
            DetectSecondaryLayoutFallback(
                Bitmap image,
                IList<AnchorCandidate> primary)
        {
            var result = new List<AnchorCandidate>();
            if (primary == null || primary.Count == 0)
            {
                return result;
            }

            List<AnchorCandidate> orderedPrimary =
                new List<AnchorCandidate>(primary);
            orderedPrimary.Sort(CompareCandidatePosition);
            using (PixelBuffer buffer = PixelBuffer.FromBitmap(image))
            {
                int width = buffer.Width;
                int height = buffer.Height;
                int xLimit = Math.Min(
                    width,
                    Math.Max(1, (int)Math.Ceiling(width * 0.31)));
                bool[] dark = new bool[checked(width * height)];
                for (int y = 0; y < height; y++)
                {
                    int sourceRow = y * width * 3;
                    int targetRow = y * width;
                    for (int x = 0; x < xLimit; x++)
                    {
                        int offset = sourceRow + x * 3;
                        int blue = buffer.Data[offset];
                        int green = buffer.Data[offset + 1];
                        int red = buffer.Data[offset + 2];
                        int maximum = Math.Max(red, Math.Max(green, blue));
                        int minimum = Math.Min(red, Math.Min(green, blue));
                        int gray = (blue * 29 +
                                    green * 150 +
                                    red * 77 + 128) >> 8;
                        if (gray <= 165 &&
                            maximum - minimum <= 58)
                        {
                            dark[targetRow + x] = true;
                        }
                    }
                }

                List<BinaryComponent> all = FindBinaryComponents(
                    dark, width, height, false);
                var characters = new List<BinaryComponent>();
                for (int index = 0; index < all.Count; index++)
                {
                    BinaryComponent component = all[index];
                    if (component.Bounds.Left >= xLimit ||
                        component.Bounds.Width < 1 ||
                        component.Bounds.Width > Math.Max(15, width * 0.03) ||
                        component.Bounds.Height < 5 ||
                        component.Bounds.Height > Math.Max(24, height * 0.028) ||
                        component.Area < 3)
                    {
                        continue;
                    }
                    characters.Add(component);
                }

                for (int primaryIndex = 0;
                     primaryIndex < orderedPrimary.Count;
                     primaryIndex++)
                {
                    AnchorCandidate parent = orderedPrimary[primaryIndex];
                    double parentTop = parent.Bounds.Top;
                    double parentBottom = primaryIndex + 1 <
                        orderedPrimary.Count
                        ? orderedPrimary[primaryIndex + 1].Bounds.Top
                        : height;
                    double expectedLeft =
                        parent.Bounds.Left + width * 0.043;
                    var parentMatches = new List<AnchorCandidate>();
                    for (int firstIndex = 0;
                         firstIndex < characters.Count;
                         firstIndex++)
                    {
                        BinaryComponent first = characters[firstIndex];
                        if (first.Bounds.Top <= parentTop ||
                            first.Bounds.Top >= parentBottom ||
                            Math.Abs(
                                first.Bounds.Left - expectedLeft) >
                                width * 0.025 ||
                            !LooksLikeParenthesis(
                                dark,
                                width,
                                first,
                                true))
                        {
                            continue;
                        }

                        BinaryComponent middle;
                        BinaryComponent last;
                        if (!TryFindParenthesisCompanions(
                                characters,
                                first,
                                width,
                                dark,
                                out middle,
                                out last))
                        {
                            continue;
                        }
                        Rectangle bounds = Rectangle.Union(
                            first.Bounds,
                            Rectangle.Union(
                                middle.Bounds,
                                last.Bounds));
                        parentMatches.Add(new AnchorCandidate
                        {
                            Level = QuestionAnchorLevel.Secondary,
                            LocalLabel = String.Empty,
                            Bounds = bounds,
                            Confidence = 0.56,
                            Source = QuestionAnchorSource.LayoutFallback,
                            RawText = "parenthesized-layout"
                        });
                    }

                    parentMatches.Sort(CompareCandidatePosition);
                    int sequence = 1;
                    double previousCenter = Double.NegativeInfinity;
                    for (int index = 0;
                         index < parentMatches.Count;
                         index++)
                    {
                        AnchorCandidate match = parentMatches[index];
                        if (CenterY(match.Bounds) - previousCenter <
                            Math.Max(4.0, match.Bounds.Height * 0.65))
                        {
                            continue;
                        }
                        match.LocalLabel = sequence.ToString();
                        result.Add(match);
                        sequence++;
                        previousCenter = CenterY(match.Bounds);
                    }
                }
            }
            return result;
        }

        private static bool TryFindParenthesisCompanions(
            IList<BinaryComponent> characters,
            BinaryComponent first,
            int imageWidth,
            bool[] dark,
            out BinaryComponent middle,
            out BinaryComponent last)
        {
            middle = null;
            last = null;
            double firstCenterY = CenterY(first.Bounds);
            double maximumGap = Math.Max(5.0, imageWidth * 0.018);
            for (int middleIndex = 0;
                 middleIndex < characters.Count;
                 middleIndex++)
            {
                BinaryComponent candidateMiddle = characters[middleIndex];
                double middleGap =
                    candidateMiddle.Bounds.Left - first.Bounds.Right;
                if (middleGap < -1 ||
                    middleGap > maximumGap ||
                    candidateMiddle.Bounds.Left <= first.Bounds.Left ||
                    Math.Abs(
                        CenterY(candidateMiddle.Bounds) -
                        firstCenterY) >
                        Math.Max(
                            first.Bounds.Height,
                            candidateMiddle.Bounds.Height) * 0.42 ||
                    candidateMiddle.Bounds.Width >
                        candidateMiddle.Bounds.Height * 1.15)
                {
                    continue;
                }

                for (int lastIndex = 0;
                     lastIndex < characters.Count;
                     lastIndex++)
                {
                    BinaryComponent candidateLast = characters[lastIndex];
                    double lastGap =
                        candidateLast.Bounds.Left -
                        candidateMiddle.Bounds.Right;
                    if (lastGap < -1 ||
                        lastGap > maximumGap ||
                        candidateLast.Bounds.Left <=
                            candidateMiddle.Bounds.Left ||
                        Math.Abs(
                            CenterY(candidateLast.Bounds) -
                            firstCenterY) >
                            Math.Max(
                                first.Bounds.Height,
                                candidateLast.Bounds.Height) * 0.42 ||
                        !LooksLikeParenthesis(
                            dark,
                            imageWidth,
                            candidateLast,
                            false) ||
                        candidateLast.Bounds.Right -
                            first.Bounds.Left >
                            imageWidth * 0.065)
                    {
                        continue;
                    }
                    middle = candidateMiddle;
                    last = candidateLast;
                    return true;
                }
            }
            return false;
        }

        private static bool LooksLikeParenthesis(
            bool[] pixels,
            int imageWidth,
            BinaryComponent component,
            bool leftParenthesis)
        {
            Rectangle bounds = component.Bounds;
            if (bounds.Height < 7 ||
                bounds.Width < 2 ||
                bounds.Width > bounds.Height * 0.62)
            {
                return false;
            }
            double topSum = 0.0;
            int topCount = 0;
            double middleSum = 0.0;
            int middleCount = 0;
            double bottomSum = 0.0;
            int bottomCount = 0;
            int occupiedRows = 0;
            for (int y = bounds.Top; y < bounds.Bottom; y++)
            {
                bool rowOccupied = false;
                double fraction = (y - bounds.Top + 0.5) /
                                  bounds.Height;
                for (int x = bounds.Left; x < bounds.Right; x++)
                {
                    if (!pixels[y * imageWidth + x])
                    {
                        continue;
                    }
                    rowOccupied = true;
                    double localX = x - bounds.Left;
                    if (fraction < 0.30)
                    {
                        topSum += localX;
                        topCount++;
                    }
                    else if (fraction > 0.70)
                    {
                        bottomSum += localX;
                        bottomCount++;
                    }
                    else
                    {
                        middleSum += localX;
                        middleCount++;
                    }
                }
                if (rowOccupied)
                {
                    occupiedRows++;
                }
            }
            if (topCount == 0 ||
                middleCount == 0 ||
                bottomCount == 0 ||
                occupiedRows < bounds.Height * 0.72)
            {
                return false;
            }
            double edgeCenter =
                ((topSum / topCount) + (bottomSum / bottomCount)) * 0.5;
            double middleCenter = middleSum / middleCount;
            return leftParenthesis
                ? edgeCenter - middleCenter >= 0.28
                : middleCenter - edgeCenter >= 0.28;
        }

        private static QuestionAnchorDetectionResult BuildResult(
            int imageWidth,
            int imageHeight,
            IList<AnchorCandidate> primaryCandidates,
            IList<AnchorCandidate> secondaryCandidates,
            bool ocrAvailable,
            string ocrLanguageTag,
            bool usedLayoutFallback,
            string message)
        {
            List<AnchorCandidate> primary = DeduplicateCandidates(
                primaryCandidates, true);
            List<AnchorCandidate> secondary = DeduplicateCandidates(
                secondaryCandidates, false);
            InferPrimaryLabels(primary);

            var anchors = new List<QuestionAnchor>();
            for (int primaryIndex = 0;
                 primaryIndex < primary.Count;
                 primaryIndex++)
            {
                AnchorCandidate candidate = primary[primaryIndex];
                double regionTop = Math.Max(0.0, candidate.Bounds.Top);
                double regionBottom = primaryIndex + 1 < primary.Count
                    ? Math.Max(
                        regionTop,
                        primary[primaryIndex + 1].Bounds.Top)
                    : imageHeight;
                string primaryLabel = String.IsNullOrEmpty(
                    candidate.LocalLabel)
                    ? (primaryIndex + 1).ToString()
                    : candidate.LocalLabel;
                var children = new List<AnchorCandidate>();
                for (int secondaryIndex = 0;
                     secondaryIndex < secondary.Count;
                     secondaryIndex++)
                {
                    AnchorCandidate child = secondary[secondaryIndex];
                    double childCenter = CenterY(child.Bounds);
                    if (childCenter >= regionTop &&
                        childCenter < regionBottom)
                    {
                        children.Add(child);
                    }
                }
                children.Sort(CompareCandidatePosition);
                double primaryLeafBottom = children.Count > 0
                    ? Math.Max(regionTop, children[0].Bounds.Top)
                    : regionBottom;
                anchors.Add(new QuestionAnchor
                {
                    Label = primaryLabel,
                    LocalLabel = primaryLabel,
                    Level = QuestionAnchorLevel.Primary,
                    AnchorBounds = NormalizeRectangle(
                        candidate.Bounds,
                        imageWidth,
                        imageHeight),
                    Bounds = NormalizeRectangle(
                        new RectangleF(
                            0,
                            (float)regionTop,
                            imageWidth,
                            (float)Math.Max(
                                0.0,
                                primaryLeafBottom - regionTop)),
                        imageWidth,
                        imageHeight),
                    Confidence = Clamp01(candidate.Confidence),
                    Source = candidate.Source,
                    RawText = candidate.RawText ?? String.Empty
                });

                for (int childIndex = 0;
                     childIndex < children.Count;
                     childIndex++)
                {
                    AnchorCandidate child = children[childIndex];
                    string localLabel = child.LocalLabel;
                    int parsedLocal;
                    if (!TryParseQuestionNumber(
                            localLabel, out parsedLocal) ||
                        parsedLocal < 1)
                    {
                        localLabel = (childIndex + 1).ToString();
                    }
                    double childTop = Math.Max(
                        regionTop, child.Bounds.Top);
                    double childBottom = childIndex + 1 < children.Count
                        ? Math.Max(
                            childTop,
                            children[childIndex + 1].Bounds.Top)
                        : regionBottom;
                    anchors.Add(new QuestionAnchor
                    {
                        Label = primaryLabel + "（" +
                                localLabel + "）",
                        LocalLabel = localLabel,
                        Level = QuestionAnchorLevel.Secondary,
                        AnchorBounds = NormalizeRectangle(
                            child.Bounds,
                            imageWidth,
                            imageHeight),
                        Bounds = NormalizeRectangle(
                            new RectangleF(
                                0,
                                (float)childTop,
                                imageWidth,
                                (float)Math.Max(
                                    0.0, childBottom - childTop)),
                            imageWidth,
                            imageHeight),
                        Confidence = Clamp01(child.Confidence),
                        Source = child.Source,
                        RawText = child.RawText ?? String.Empty
                    });
                }
            }

            anchors.Sort(delegate(
                QuestionAnchor left, QuestionAnchor right)
            {
                int vertical = left.AnchorBounds.Y.CompareTo(
                    right.AnchorBounds.Y);
                if (vertical != 0)
                {
                    return vertical;
                }
                return ((int)left.Level).CompareTo((int)right.Level);
            });
            return new QuestionAnchorDetectionResult
            {
                Anchors = anchors,
                OcrAvailable = ocrAvailable,
                UsedLayoutFallback = usedLayoutFallback,
                OcrLanguageTag = ocrLanguageTag ?? String.Empty,
                Message = message ?? String.Empty
            };
        }

        private static List<AnchorCandidate> DeduplicateCandidates(
            IList<AnchorCandidate> source,
            bool mergeLabels)
        {
            var ordered = source == null
                ? new List<AnchorCandidate>()
                : new List<AnchorCandidate>(source);
            ordered.Sort(CompareCandidatePosition);
            var result = new List<AnchorCandidate>();
            for (int index = 0; index < ordered.Count; index++)
            {
                AnchorCandidate candidate = ordered[index];
                if (candidate.Bounds.Width <= 0 ||
                    candidate.Bounds.Height <= 0)
                {
                    continue;
                }
                int duplicateIndex = -1;
                for (int existingIndex = result.Count - 1;
                     existingIndex >= 0;
                     existingIndex--)
                {
                    AnchorCandidate existing = result[existingIndex];
                    double verticalDistance = Math.Abs(
                        CenterY(existing.Bounds) -
                        CenterY(candidate.Bounds));
                    double tolerance = Math.Max(
                        existing.Bounds.Height,
                        candidate.Bounds.Height) * 0.78;
                    if (verticalDistance <= tolerance)
                    {
                        duplicateIndex = existingIndex;
                        break;
                    }
                    if (CenterY(candidate.Bounds) >
                        CenterY(existing.Bounds) + tolerance * 2.0)
                    {
                        break;
                    }
                }
                if (duplicateIndex < 0)
                {
                    result.Add(candidate);
                    continue;
                }

                AnchorCandidate preferred = result[duplicateIndex];
                AnchorCandidate other = candidate;
                if (candidate.Confidence > preferred.Confidence)
                {
                    preferred = candidate;
                    other = result[duplicateIndex];
                }
                if (mergeLabels &&
                    String.IsNullOrEmpty(preferred.LocalLabel) &&
                    !String.IsNullOrEmpty(other.LocalLabel))
                {
                    preferred.LocalLabel = other.LocalLabel;
                }
                if (preferred.Source != other.Source)
                {
                    preferred.Source = QuestionAnchorSource.Merged;
                }
                if (!String.IsNullOrEmpty(other.RawText) &&
                    preferred.RawText.IndexOf(
                        other.RawText,
                        StringComparison.Ordinal) < 0)
                {
                    preferred.RawText =
                        preferred.RawText + " | " + other.RawText;
                }
                result[duplicateIndex] = preferred;
            }
            result.Sort(CompareCandidatePosition);
            return result;
        }

        private static void InferPrimaryLabels(
            IList<AnchorCandidate> primary)
        {
            if (primary == null || primary.Count == 0)
            {
                return;
            }
            int bestStart = 1;
            double bestScore = Double.NegativeInfinity;
            bool foundNumeric = false;
            for (int seedIndex = 0;
                 seedIndex < primary.Count;
                 seedIndex++)
            {
                int seedValue;
                if (!TryParseQuestionNumber(
                        primary[seedIndex].LocalLabel,
                        out seedValue))
                {
                    continue;
                }
                int candidateStart = seedValue - seedIndex;
                if (candidateStart < 1)
                {
                    continue;
                }
                foundNumeric = true;
                double score = 0.0;
                for (int index = 0; index < primary.Count; index++)
                {
                    int actual;
                    if (!TryParseQuestionNumber(
                            primary[index].LocalLabel,
                            out actual))
                    {
                        continue;
                    }
                    double weight = Math.Max(
                        0.25, primary[index].Confidence);
                    if (actual == candidateStart + index)
                    {
                        score += weight;
                    }
                    else
                    {
                        score -= weight * 1.4;
                    }
                }
                if (score > bestScore)
                {
                    bestScore = score;
                    bestStart = candidateStart;
                }
            }
            if (!foundNumeric)
            {
                bestStart = 1;
            }

            for (int index = 0; index < primary.Count; index++)
            {
                if (String.IsNullOrEmpty(primary[index].LocalLabel))
                {
                    primary[index].LocalLabel =
                        (bestStart + index).ToString();
                    primary[index].Confidence = Math.Min(
                        primary[index].Confidence,
                        foundNumeric ? 0.82 : 0.62);
                }
            }
        }

        private static bool TryParseQuestionNumber(
            string text, out int value)
        {
            value = 0;
            if (String.IsNullOrWhiteSpace(text))
            {
                return false;
            }
            string compact = text.Trim();
            if (Int32.TryParse(compact, out value))
            {
                return value >= 0;
            }

            int total = 0;
            int pending = 0;
            for (int index = 0; index < compact.Length; index++)
            {
                int digit = ChineseDigit(compact[index]);
                if (digit >= 0)
                {
                    pending = digit;
                    continue;
                }
                if (compact[index] == '十')
                {
                    total += (pending == 0 ? 1 : pending) * 10;
                    pending = 0;
                    continue;
                }
                if (compact[index] == '百')
                {
                    total += (pending == 0 ? 1 : pending) * 100;
                    pending = 0;
                    continue;
                }
                return false;
            }
            total += pending;
            if (total < 1)
            {
                return false;
            }
            value = total;
            return true;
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

        private static List<BinaryComponent> FindBinaryComponents(
            bool[] pixels,
            int width,
            int height,
            bool eightConnected)
        {
            bool[] visited = new bool[pixels.Length];
            int[] queue = new int[pixels.Length];
            var result = new List<BinaryComponent>();
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    int seed = row + x;
                    if (!pixels[seed] || visited[seed])
                    {
                        continue;
                    }
                    int head = 0;
                    int tail = 0;
                    queue[tail++] = seed;
                    visited[seed] = true;
                    int left = x;
                    int right = x;
                    int top = y;
                    int bottom = y;
                    int area = 0;
                    while (head < tail)
                    {
                        int current = queue[head++];
                        int currentY = current / width;
                        int currentX = current - currentY * width;
                        area++;
                        if (currentX < left) left = currentX;
                        if (currentX > right) right = currentX;
                        if (currentY < top) top = currentY;
                        if (currentY > bottom) bottom = currentY;

                        int startY = Math.Max(0, currentY - 1);
                        int endY = Math.Min(height - 1, currentY + 1);
                        int startX = Math.Max(0, currentX - 1);
                        int endX = Math.Min(width - 1, currentX + 1);
                        for (int nextY = startY;
                             nextY <= endY;
                             nextY++)
                        {
                            int nextRow = nextY * width;
                            for (int nextX = startX;
                                 nextX <= endX;
                                 nextX++)
                            {
                                if (!eightConnected &&
                                    nextX != currentX &&
                                    nextY != currentY)
                                {
                                    continue;
                                }
                                int next = nextRow + nextX;
                                if (pixels[next] && !visited[next])
                                {
                                    visited[next] = true;
                                    queue[tail++] = next;
                                }
                            }
                        }
                    }
                    result.Add(new BinaryComponent
                    {
                        Area = area,
                        Bounds = Rectangle.FromLTRB(
                            left,
                            top,
                            right + 1,
                            bottom + 1)
                    });
                }
            }
            return result;
        }

        private static int CountEnclosedHoles(
            bool[] glyph,
            int width,
            int height,
            Rectangle glyphBounds)
        {
            Rectangle bounds = Rectangle.Intersect(
                new Rectangle(
                    glyphBounds.Left - 1,
                    glyphBounds.Top - 1,
                    glyphBounds.Width + 2,
                    glyphBounds.Height + 2),
                new Rectangle(0, 0, width, height));
            if (bounds.Width < 3 || bounds.Height < 3)
            {
                return 0;
            }

            int localWidth = bounds.Width;
            int localHeight = bounds.Height;
            bool[] background = new bool[checked(localWidth * localHeight)];
            for (int y = 0; y < localHeight; y++)
            {
                int sourceRow = (bounds.Top + y) * width + bounds.Left;
                int targetRow = y * localWidth;
                for (int x = 0; x < localWidth; x++)
                {
                    background[targetRow + x] =
                        !glyph[sourceRow + x];
                }
            }
            List<BinaryComponent> components = FindBinaryComponents(
                background, localWidth, localHeight, false);
            int holes = 0;
            for (int index = 0; index < components.Count; index++)
            {
                Rectangle componentBounds = components[index].Bounds;
                bool touchesEdge =
                    componentBounds.Left == 0 ||
                    componentBounds.Top == 0 ||
                    componentBounds.Right == localWidth ||
                    componentBounds.Bottom == localHeight;
                if (!touchesEdge &&
                    components[index].Area >= 1)
                {
                    holes++;
                }
            }
            return holes;
        }

        private static NormalizedRectangle NormalizeRectangle(
            RectangleF bounds,
            int imageWidth,
            int imageHeight)
        {
            if (imageWidth < 1 || imageHeight < 1)
            {
                return new NormalizedRectangle();
            }
            return new NormalizedRectangle(
                bounds.Left / imageWidth,
                bounds.Top / imageHeight,
                bounds.Width / imageWidth,
                bounds.Height / imageHeight).Clamp();
        }

        private static double CenterY(RectangleF bounds)
        {
            return bounds.Top + bounds.Height * 0.5;
        }

        private static double CenterY(Rectangle bounds)
        {
            return bounds.Top + bounds.Height * 0.5;
        }

        private static int CompareCandidatePosition(
            AnchorCandidate left,
            AnchorCandidate right)
        {
            int vertical = CenterY(left.Bounds).CompareTo(
                CenterY(right.Bounds));
            if (vertical != 0)
            {
                return vertical;
            }
            return left.Bounds.Left.CompareTo(right.Bounds.Left);
        }

        private static double Clamp01(double value)
        {
            return Math.Max(0.0, Math.Min(1.0, value));
        }

        private sealed class AnchorCandidate
        {
            public AnchorCandidate()
            {
                LocalLabel = String.Empty;
                RawText = String.Empty;
            }

            public QuestionAnchorLevel Level;
            public string LocalLabel;
            public RectangleF Bounds;
            public double Confidence;
            public QuestionAnchorSource Source;
            public string RawText;
        }

        private sealed class OcrLineBox
        {
            public OcrLineBox()
            {
                Words = new List<OcrWordBox>();
            }

            public List<OcrWordBox> Words { get; private set; }

            public string GetCompactText()
            {
                var builder = new StringBuilder();
                for (int index = 0; index < Words.Count; index++)
                {
                    builder.Append(Words[index].Text);
                }
                return Regex.Replace(
                    builder.ToString(), @"\s+", String.Empty);
            }
        }

        private sealed class OcrWordBox
        {
            public string Text;
            public RectangleF Bounds;
        }

        private sealed class BinaryComponent
        {
            public int Area;
            public Rectangle Bounds;
        }
    }
}
