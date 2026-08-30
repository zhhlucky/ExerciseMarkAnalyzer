using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ExerciseMarkAnalyzer.Core
{
    public sealed class AnswerAreaDetectionResult
    {
        public AnswerAreaDetectionResult()
        {
            AnswerAreas = new List<QuestionRegion>();
            Message = String.Empty;
        }

        public List<QuestionRegion> AnswerAreas { get; internal set; }
        public int UnderlineCount { get; internal set; }
        public int BoxCount { get; internal set; }
        public int ParenthesisCount { get; internal set; }
        public bool RequiresReview { get; internal set; }
        public string Message { get; internal set; }
    }

    /// <summary>
    /// Finds common answer locations inside one question: long underlines,
    /// outlined boxes and an empty pair of parentheses. Candidates use full
    /// page normalized coordinates so the same zones can be applied after
    /// every student page is aligned.
    /// </summary>
    public static class AnswerAreaDetector
    {
        public static AnswerAreaDetectionResult Detect(
            Bitmap page,
            QuestionRegion question)
        {
            if (page == null)
            {
                throw new ArgumentNullException("page");
            }
            if (question == null)
            {
                throw new ArgumentNullException("question");
            }

            Rectangle questionPixels = ToPixels(
                question.Bounds,
                page.Width,
                page.Height);
            var result = new AnswerAreaDetectionResult();
            if (questionPixels.Width < 40 ||
                questionPixels.Height < 24)
            {
                result.RequiresReview = true;
                result.Message = "题框过小，无法可靠拆分多个答案区域。";
                return result;
            }

            using (PixelBuffer source =
                PixelBuffer.FromBitmapRegion(
                    page,
                    questionPixels))
            {
                bool[] dark = CreateDarkMask(source);
                List<InkComponent> components =
                    FindComponents(
                        dark,
                        source.Width,
                        source.Height);
                double textHeight =
                    EstimateTextHeight(
                        components,
                        source.Height);
                var candidates = new List<AreaCandidate>();
                candidates.AddRange(DetectUnderlines(
                    dark,
                    source.Width,
                    source.Height,
                    textHeight));
                candidates.AddRange(DetectBoxes(
                    dark,
                    source.Width,
                    source.Height,
                    textHeight,
                    components));
                candidates.AddRange(DetectParenthesisPairs(
                    dark,
                    source.Width,
                    source.Height,
                    textHeight,
                    components));

                List<AreaCandidate> merged =
                    MergeCandidates(candidates)
                    .OrderBy(item => item.Bounds.Top)
                    .ThenBy(item => item.Bounds.Left)
                    .ToList();
                if (merged.Count > 12)
                {
                    result.RequiresReview = true;
                    result.Message =
                        "检测到过多规则线框，可能是表格或作图网格；" +
                        "未自动拆分，请使用整题判断或手动框空格。";
                    return result;
                }

                for (int index = 0;
                     index < merged.Count;
                     index++)
                {
                    AreaCandidate candidate = merged[index];
                    NormalizedRectangle bounds = MapToPage(
                        candidate.Bounds,
                        questionPixels,
                        page.Width,
                        page.Height);
                    result.AnswerAreas.Add(new QuestionRegion
                    {
                        Number =
                            question.Number +
                            "-空" + (index + 1),
                        DisplayName =
                            "第" + question.Number +
                            "题-空" + (index + 1),
                        SortOrder = index + 1,
                        Bounds = bounds,
                        Enabled = true,
                        EvaluationMode =
                            QuestionEvaluationMode.WholeQuestion,
                        ParentQuestionId = question.Id,
                        IsAnswerArea = true,
                        Notes = candidate.Kind
                    });
                    if (candidate.Kind == "横线空")
                    {
                        result.UnderlineCount++;
                    }
                    else if (candidate.Kind == "方框空")
                    {
                        result.BoxCount++;
                    }
                    else
                    {
                        result.ParenthesisCount++;
                    }
                }
            }

            result.RequiresReview =
                result.AnswerAreas.Count == 1;
            result.Message = String.Format(
                "找到 {0} 个答案区域：横线 {1}、方框 {2}、括号 {3}。" +
                "{4}",
                result.AnswerAreas.Count,
                result.UnderlineCount,
                result.BoxCount,
                result.ParenthesisCount,
                result.AnswerAreas.Count >= 2
                    ? "已按多空题逐空识别。"
                    : "少于两个答案区时仍按整题识别。");
            return result;
        }

        private static bool[] CreateDarkMask(PixelBuffer source)
        {
            bool[] dark =
                new bool[checked(source.Width * source.Height)];
            for (int index = 0; index < dark.Length; index++)
            {
                int pixel = index * 3;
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
                dark[index] =
                    luminance < 155 &&
                    maximum - minimum < 54;
            }
            return dark;
        }

        private static List<InkComponent> FindComponents(
            bool[] pixels,
            int width,
            int height)
        {
            int total = checked(width * height);
            bool[] visited = new bool[total];
            int[] queue = new int[total];
            var result = new List<InkComponent>();
            for (int start = 0; start < total; start++)
            {
                if (!pixels[start] || visited[start])
                {
                    continue;
                }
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
                            if (pixels[next] && !visited[next])
                            {
                                visited[next] = true;
                                queue[tail++] = next;
                            }
                        }
                    }
                }
                result.Add(new InkComponent
                {
                    Bounds = Rectangle.FromLTRB(
                        left,
                        top,
                        right + 1,
                        bottom + 1),
                    PixelCount = tail
                });
            }
            return result;
        }

        private static double EstimateTextHeight(
            IEnumerable<InkComponent> components,
            int imageHeight)
        {
            List<int> heights = components
                .Where(item =>
                    item.Bounds.Height >= 4 &&
                    item.Bounds.Height <=
                        Math.Max(12, imageHeight * 0.20) &&
                    item.Bounds.Width <=
                        item.Bounds.Height * 4.5 &&
                    item.PixelCount >= 3)
                .Select(item => item.Bounds.Height)
                .OrderBy(value => value)
                .ToList();
            if (heights.Count == 0)
            {
                return Math.Max(
                    10.0,
                    Math.Min(28.0, imageHeight / 8.0));
            }
            return heights[heights.Count / 2];
        }

        private static IEnumerable<AreaCandidate>
            DetectUnderlines(
                bool[] dark,
                int width,
                int height,
                double textHeight)
        {
            var result = new List<AreaCandidate>();
            int minimumLength = Math.Max(
                18,
                (int)Math.Round(textHeight * 1.45));
            int maximumLength = Math.Max(
                minimumLength,
                (int)Math.Round(width * 0.52));
            int maximumGap = 2;
            for (int y = 1; y < height - 1; y++)
            {
                int x = 0;
                while (x < width)
                {
                    while (x < width &&
                           !dark[y * width + x])
                    {
                        x++;
                    }
                    if (x >= width)
                    {
                        break;
                    }
                    int start = x;
                    int lastDark = x;
                    int darkCount = 0;
                    int gap = 0;
                    while (x < width)
                    {
                        if (dark[y * width + x])
                        {
                            darkCount++;
                            lastDark = x;
                            gap = 0;
                        }
                        else
                        {
                            gap++;
                            if (gap > maximumGap)
                            {
                                break;
                            }
                        }
                        x++;
                    }
                    int length = lastDark - start + 1;
                    if (length >= minimumLength &&
                        length <= maximumLength &&
                        darkCount / (double)length >= 0.72 &&
                        !HasPairedVerticalJunctions(
                            dark,
                            width,
                            height,
                            start,
                            lastDark,
                            y,
                            textHeight) &&
                        !HasMultipleVerticalJunctions(
                            dark,
                            width,
                            height,
                            start,
                            lastDark,
                            y,
                            textHeight))
                    {
                        int top = Math.Max(
                            0,
                            y - (int)Math.Round(
                                textHeight * 1.45));
                        int bottom = Math.Min(
                            height,
                            y + (int)Math.Round(
                                textHeight * 0.48) + 1);
                        int side = Math.Max(
                            2,
                            (int)Math.Round(
                                textHeight * 0.25));
                        result.Add(new AreaCandidate
                        {
                            Bounds = Rectangle.FromLTRB(
                                Math.Max(0, start - side),
                                top,
                                Math.Min(
                                    width,
                                    lastDark + side + 1),
                                bottom),
                            Kind = "横线空"
                        });
                    }
                    x = Math.Max(x, lastDark + 1);
                }
            }
            return result;
        }

        private static bool HasPairedVerticalJunctions(
            bool[] dark,
            int width,
            int height,
            int left,
            int right,
            int y,
            double textHeight)
        {
            int reach = Math.Max(
                4,
                (int)Math.Round(textHeight * 0.70));
            return HasVerticalStrokeAt(
                    dark,
                    width,
                    height,
                    left,
                    y,
                    reach) &&
                HasVerticalStrokeAt(
                    dark,
                    width,
                    height,
                    right,
                    y,
                    reach);
        }

        private static bool HasMultipleVerticalJunctions(
            bool[] dark,
            int width,
            int height,
            int left,
            int right,
            int y,
            double textHeight)
        {
            int reach = Math.Max(
                4,
                (int)Math.Round(textHeight * 0.70));
            int groups = 0;
            bool insideGroup = false;
            for (int x = Math.Max(0, left);
                 x <= Math.Min(width - 1, right);
                 x++)
            {
                bool vertical = HasVerticalStrokeAt(
                    dark,
                    width,
                    height,
                    x,
                    y,
                    reach);
                if (vertical)
                {
                    if (!insideGroup)
                    {
                        groups++;
                        if (groups >= 2)
                        {
                            return true;
                        }
                    }
                    insideGroup = true;
                }
                else
                {
                    insideGroup = false;
                }
            }
            return false;
        }

        private static bool HasVerticalStrokeAt(
            bool[] dark,
            int width,
            int height,
            int x,
            int centerY,
            int reach)
        {
            int top = Math.Max(0, centerY - reach);
            int bottom = Math.Min(height - 1, centerY + reach);
            int sampled = 0;
            int hits = 0;
            for (int y = top; y <= bottom; y++)
            {
                if (Math.Abs(y - centerY) <= 1)
                {
                    continue;
                }
                sampled++;
                for (int dx = -1; dx <= 1; dx++)
                {
                    int testX = x + dx;
                    if (testX >= 0 &&
                        testX < width &&
                        dark[y * width + testX])
                    {
                        hits++;
                        break;
                    }
                }
            }
            return sampled >= 4 &&
                hits >= Math.Max(
                    3,
                    // A table's top and bottom rules have vertical borders
                    // on only one side of the horizontal stroke. Requiring
                    // a majority on both sides misses those one-sided
                    // junctions, so accept a strong 40% run here.
                    (int)Math.Ceiling(sampled * 0.40));
        }

        private static IEnumerable<AreaCandidate> DetectBoxes(
            bool[] dark,
            int width,
            int height,
            double textHeight,
            IEnumerable<InkComponent> components)
        {
            var result = new List<AreaCandidate>();
            foreach (InkComponent component in components)
            {
                Rectangle box = component.Bounds;
                if (box.Width < Math.Max(7, textHeight * 0.65) ||
                    box.Height < Math.Max(7, textHeight * 0.65) ||
                    box.Width > textHeight * 5.2 ||
                    box.Height > textHeight * 3.6)
                {
                    continue;
                }
                double aspect =
                    box.Width / (double)Math.Max(1, box.Height);
                if (aspect < 0.48 || aspect > 2.4)
                {
                    continue;
                }
                int edge = CountEdgePixels(
                    dark,
                    width,
                    height,
                    box);
                int perimeter = Math.Max(
                    1,
                    2 * box.Width + 2 * box.Height - 4);
                double edgeDensity =
                    edge / (double)perimeter;
                double fill =
                    component.PixelCount /
                    (double)Math.Max(
                        1,
                        box.Width * box.Height);
                if (edgeDensity < 0.42 ||
                    fill > 0.48)
                {
                    continue;
                }
                int padding = Math.Max(
                    2,
                    (int)Math.Round(textHeight * 0.28));
                result.Add(new AreaCandidate
                {
                    Bounds = Expand(
                        box,
                        padding,
                        width,
                        height),
                    Kind = "方框空"
                });
            }
            return result;
        }

        private static IEnumerable<AreaCandidate>
            DetectParenthesisPairs(
                bool[] dark,
                int width,
                int height,
                double textHeight,
                IList<InkComponent> components)
        {
            List<InkComponent> narrow = components
                .Where(item =>
                    item.Bounds.Height >=
                        Math.Max(6, textHeight * 0.70) &&
                    item.Bounds.Height <=
                        textHeight * 2.2 &&
                    item.Bounds.Width >= 1 &&
                    item.Bounds.Width <=
                        Math.Max(7, textHeight * 0.80) &&
                    item.PixelCount /
                        (double)Math.Max(
                            1,
                            item.Bounds.Width *
                            item.Bounds.Height) <= 0.62)
                .OrderBy(item => item.Bounds.Left)
                .ToList();
            var result = new List<AreaCandidate>();
            for (int leftIndex = 0;
                 leftIndex < narrow.Count;
                 leftIndex++)
            {
                InkComponent left = narrow[leftIndex];
                if (!LooksLikeParenthesis(
                    dark,
                    width,
                    height,
                    left,
                    true))
                {
                    continue;
                }
                for (int rightIndex = leftIndex + 1;
                     rightIndex < narrow.Count;
                     rightIndex++)
                {
                    InkComponent right = narrow[rightIndex];
                    if (!LooksLikeParenthesis(
                        dark,
                        width,
                        height,
                        right,
                        false))
                    {
                        continue;
                    }
                    int gap =
                        right.Bounds.Left -
                        left.Bounds.Right;
                    if (gap <
                        Math.Max(3, textHeight * 0.30))
                    {
                        continue;
                    }
                    if (gap > textHeight * 6.2)
                    {
                        break;
                    }
                    double heightRatio =
                        Math.Max(
                            left.Bounds.Height,
                            right.Bounds.Height) /
                        (double)Math.Max(
                            1,
                            Math.Min(
                                left.Bounds.Height,
                                right.Bounds.Height));
                    double centerDifference =
                        Math.Abs(
                            CenterY(left.Bounds) -
                            CenterY(right.Bounds));
                    if (heightRatio > 1.38 ||
                        centerDifference >
                            textHeight * 0.32)
                    {
                        continue;
                    }
                    Rectangle pair = Rectangle.FromLTRB(
                        left.Bounds.Left,
                        Math.Min(
                            left.Bounds.Top,
                            right.Bounds.Top),
                        right.Bounds.Right,
                        Math.Max(
                            left.Bounds.Bottom,
                            right.Bounds.Bottom));
                    // The reference answer location must be empty.  Reject
                    // numbered sub-question labels such as (1) wherever they
                    // occur (including indented and second-column layouts),
                    // instead of relying on their horizontal page position.
                    bool printedContentInside =
                        HasInkInside(
                            dark,
                            width,
                            height,
                            Rectangle.FromLTRB(
                                left.Bounds.Right,
                                pair.Top,
                                right.Bounds.Left,
                                pair.Bottom),
                            0.025);
                    if (printedContentInside)
                    {
                        continue;
                    }
                    int padding = Math.Max(
                        2,
                        (int)Math.Round(
                            textHeight * 0.30));
                    result.Add(new AreaCandidate
                    {
                        Bounds = Expand(
                            pair,
                            padding,
                            width,
                            height),
                        Kind = "括号空"
                    });
                    break;
                }
            }
            return result;
        }

        private static bool LooksLikeParenthesis(
            bool[] dark,
            int width,
            int height,
            InkComponent component,
            bool leftParenthesis)
        {
            Rectangle bounds = Rectangle.Intersect(
                component.Bounds,
                new Rectangle(0, 0, width, height));
            if (bounds.Width < 2 || bounds.Height < 6)
            {
                return false;
            }

            double topCenter;
            double middleCenter;
            double bottomCenter;
            int topCount;
            int middleCount;
            int bottomCount;
            MeasureHorizontalCenter(
                dark,
                width,
                bounds,
                bounds.Top,
                bounds.Top + Math.Max(1, bounds.Height / 3),
                out topCenter,
                out topCount);
            MeasureHorizontalCenter(
                dark,
                width,
                bounds,
                bounds.Top + bounds.Height / 3,
                bounds.Top + Math.Max(
                    bounds.Height / 3 + 1,
                    (bounds.Height * 2) / 3),
                out middleCenter,
                out middleCount);
            MeasureHorizontalCenter(
                dark,
                width,
                bounds,
                bounds.Top + (bounds.Height * 2) / 3,
                bounds.Bottom,
                out bottomCenter,
                out bottomCount);
            if (topCount == 0 ||
                middleCount == 0 ||
                bottomCount == 0)
            {
                return false;
            }

            double endCenter =
                (topCenter + bottomCenter) * 0.5;
            double minimumCurve = Math.Max(
                0.35,
                bounds.Width * 0.07);
            return leftParenthesis
                ? middleCenter <= endCenter - minimumCurve
                : middleCenter >= endCenter + minimumCurve;
        }

        private static void MeasureHorizontalCenter(
            bool[] dark,
            int width,
            Rectangle bounds,
            int top,
            int bottom,
            out double center,
            out int count)
        {
            long sum = 0;
            count = 0;
            int scanTop = Math.Max(bounds.Top, top);
            int scanBottom = Math.Min(bounds.Bottom, bottom);
            for (int y = scanTop; y < scanBottom; y++)
            {
                int row = y * width;
                for (int x = bounds.Left;
                     x < bounds.Right;
                     x++)
                {
                    if (!dark[row + x])
                    {
                        continue;
                    }
                    sum += x;
                    count++;
                }
            }
            center = count == 0
                ? 0.0
                : sum / (double)count;
        }

        private static List<AreaCandidate> MergeCandidates(
            IEnumerable<AreaCandidate> source)
        {
            var result = new List<AreaCandidate>();
            foreach (AreaCandidate candidate in source
                .Where(item =>
                    item != null &&
                    item.Bounds.Width >= 6 &&
                    item.Bounds.Height >= 5)
                .OrderBy(item => item.Bounds.Top)
                .ThenBy(item => item.Bounds.Left))
            {
                int match = -1;
                for (int index = 0;
                     index < result.Count;
                     index++)
                {
                    Rectangle intersection =
                        Rectangle.Intersect(
                            result[index].Bounds,
                            candidate.Bounds);
                    int smaller = Math.Min(
                        result[index].Bounds.Width *
                            result[index].Bounds.Height,
                        candidate.Bounds.Width *
                            candidate.Bounds.Height);
                    if (intersection.Width *
                            intersection.Height >=
                        smaller * 0.42)
                    {
                        match = index;
                        break;
                    }
                }
                if (match < 0)
                {
                    result.Add(candidate);
                }
                else
                {
                    result[match].Bounds =
                        Rectangle.Union(
                            result[match].Bounds,
                            candidate.Bounds);
                    if (candidate.Kind == "括号空")
                    {
                        result[match].Kind =
                            candidate.Kind;
                    }
                }
            }
            return result;
        }

        private static int CountEdgePixels(
            bool[] dark,
            int width,
            int height,
            Rectangle bounds)
        {
            int count = 0;
            int right = Math.Min(width - 1, bounds.Right - 1);
            int bottom = Math.Min(height - 1, bounds.Bottom - 1);
            int left = Math.Max(0, bounds.Left);
            int top = Math.Max(0, bounds.Top);
            for (int x = left; x <= right; x++)
            {
                if (dark[top * width + x]) count++;
                if (bottom != top &&
                    dark[bottom * width + x]) count++;
            }
            for (int y = top + 1; y < bottom; y++)
            {
                if (dark[y * width + left]) count++;
                if (right != left &&
                    dark[y * width + right]) count++;
            }
            return count;
        }

        private static bool HasInkInside(
            bool[] dark,
            int width,
            int height,
            Rectangle bounds,
            double minimumDensity)
        {
            Rectangle scan = Rectangle.Intersect(
                bounds,
                new Rectangle(0, 0, width, height));
            if (scan.Width < 1 || scan.Height < 1)
            {
                return false;
            }
            int ink = 0;
            for (int y = scan.Top; y < scan.Bottom; y++)
            {
                int row = y * width;
                for (int x = scan.Left; x < scan.Right; x++)
                {
                    if (dark[row + x])
                    {
                        ink++;
                    }
                }
            }
            return ink /
                (double)Math.Max(
                    1,
                    scan.Width * scan.Height) >=
                minimumDensity;
        }

        private static Rectangle Expand(
            Rectangle bounds,
            int padding,
            int width,
            int height)
        {
            return Rectangle.FromLTRB(
                Math.Max(0, bounds.Left - padding),
                Math.Max(0, bounds.Top - padding),
                Math.Min(width, bounds.Right + padding),
                Math.Min(height, bounds.Bottom + padding));
        }

        private static double CenterY(Rectangle bounds)
        {
            return bounds.Top + bounds.Height * 0.5;
        }

        private static Rectangle ToPixels(
            NormalizedRectangle region,
            int width,
            int height)
        {
            NormalizedRectangle bounds = region.Clamp();
            int left = Math.Max(
                0,
                Math.Min(
                    width - 1,
                    (int)Math.Floor(
                        bounds.X * width)));
            int top = Math.Max(
                0,
                Math.Min(
                    height - 1,
                    (int)Math.Floor(
                        bounds.Y * height)));
            int right = Math.Max(
                left + 1,
                Math.Min(
                    width,
                    (int)Math.Ceiling(
                        bounds.Right * width)));
            int bottom = Math.Max(
                top + 1,
                Math.Min(
                    height,
                    (int)Math.Ceiling(
                        bounds.Bottom * height)));
            return Rectangle.FromLTRB(
                left,
                top,
                right,
                bottom);
        }

        private static NormalizedRectangle MapToPage(
            Rectangle local,
            Rectangle question,
            int pageWidth,
            int pageHeight)
        {
            Rectangle page = Rectangle.FromLTRB(
                question.Left + local.Left,
                question.Top + local.Top,
                question.Left + local.Right,
                question.Top + local.Bottom);
            return new NormalizedRectangle(
                page.Left / (double)pageWidth,
                page.Top / (double)pageHeight,
                page.Width / (double)pageWidth,
                page.Height / (double)pageHeight).Clamp();
        }

        private sealed class InkComponent
        {
            public Rectangle Bounds;
            public int PixelCount;
        }

        private sealed class AreaCandidate
        {
            public Rectangle Bounds;
            public string Kind;
        }
    }
}
