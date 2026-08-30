using ExerciseMarkAnalyzer.Core;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

internal static class AnswerAreaDetectorRegression
{
    private const int PageWidth = 1000;
    private const int PageHeight = 500;

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1)
            {
                throw new ArgumentException(
                    "Expected one output-directory argument.");
            }

            string outputDirectory = Path.GetFullPath(args[0]);
            Directory.CreateDirectory(outputDirectory);

            TestMixedAnswerAreas(outputDirectory);
            TestNumberedParenthesisIsIgnored(outputDirectory);
            TestStraightNarrowStrokesAreIgnored(outputDirectory);
            TestTableAndFullWidthDividerAreIgnored(outputDirectory);

            Console.WriteLine(
                "answer-area-detector=PASS; mixed=3; underline=1; " +
                "box=1; parenthesis=1; numbered-parenthesis=ignored; " +
                "straight-strokes=ignored; " +
                "table=ignored; full-width-divider=ignored; " +
                "coordinates=page-normalized");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void TestMixedAnswerAreas(string outputDirectory)
    {
        var question = CreateQuestion(
            "1",
            new NormalizedRectangle(0.10, 0.10, 0.80, 0.80));
        using (var page = CreateWhitePage(PageWidth, PageHeight))
        using (Graphics graphics = Graphics.FromImage(page))
        using (var pen = new Pen(Color.FromArgb(24, 24, 24), 2.0f))
        {
            PrepareGraphics(graphics);

            // One long underline. It is deliberately well below the other
            // answer areas so candidate merging cannot hide duplicate output.
            graphics.DrawLine(pen, 220, 300, 420, 300);

            // One empty answer box.
            graphics.DrawRectangle(pen, 500, 140, 44, 38);

            // One empty ASCII parenthesis pair. The arcs are separate dark
            // components and the interior contains no printed digit.
            DrawParenthesisPair(graphics, pen, 650, 138, 72, 44);

            string path = Path.Combine(
                outputDirectory,
                "mixed-answer-areas.png");
            page.Save(path, ImageFormat.Png);

            AnswerAreaDetectionResult result =
                AnswerAreaDetector.Detect(page, question);

            Assert(
                result.AnswerAreas.Count == 3,
                "Mixed question must contain exactly three answer areas, got " +
                result.AnswerAreas.Count + ".");
            Assert(
                result.UnderlineCount == 1,
                "Expected exactly one underline answer area.");
            Assert(
                result.BoxCount == 1,
                "Expected exactly one box answer area.");
            Assert(
                result.ParenthesisCount == 1,
                "Expected exactly one parenthesis answer area.");

            AssertContainsExactlyOne(
                result,
                320.0 / PageWidth,
                300.0 / PageHeight,
                "underline");
            AssertContainsExactlyOne(
                result,
                522.0 / PageWidth,
                159.0 / PageHeight,
                "box");
            AssertContainsExactlyOne(
                result,
                686.0 / PageWidth,
                160.0 / PageHeight,
                "parenthesis");

            foreach (QuestionRegion area in result.AnswerAreas)
            {
                Assert(
                    area.IsAnswerArea,
                    "Every detected child must be marked IsAnswerArea.");
                Assert(
                    String.Equals(
                        area.ParentQuestionId,
                        question.Id,
                        StringComparison.Ordinal),
                    "Every detected child must retain its parent question ID.");
                Assert(
                    IsInside(area.Bounds, question.Bounds),
                    "AnswerArea.Bounds must use full-page normalized " +
                    "coordinates inside the parent question.");
            }
        }
    }

    private static void TestNumberedParenthesisIsIgnored(
        string outputDirectory)
    {
        const int width = 600;
        const int height = 260;
        var question = CreateQuestion(
            "2",
            new NormalizedRectangle(0.10, 0.10, 0.80, 0.80));
        using (var page = CreateWhitePage(width, height))
        using (Graphics graphics = Graphics.FromImage(page))
        using (var pen = new Pen(Color.FromArgb(20, 20, 20), 2.0f))
        using (var brush = new SolidBrush(Color.FromArgb(20, 20, 20)))
        {
            PrepareGraphics(graphics);
            DrawParenthesisPair(graphics, pen, 190, 98, 80, 44);

            // Deterministic printed "1": enough neutral-dark ink between the
            // two parentheses to identify this as a numbered label, not an
            // empty answer location.
            graphics.FillRectangle(brush, 229, 107, 4, 26);

            string path = Path.Combine(
                outputDirectory,
                "numbered-parenthesis-negative.png");
            page.Save(path, ImageFormat.Png);

            AnswerAreaDetectionResult result =
                AnswerAreaDetector.Detect(page, question);
            Assert(
                result.ParenthesisCount == 0,
                "Printed (1) must not be detected as a parenthesis answer area.");
            Assert(
                result.AnswerAreas.Count == 0,
                "Printed (1) must not create any answer area.");
        }
    }

    private static void TestTableAndFullWidthDividerAreIgnored(
        string outputDirectory)
    {
        var question = CreateQuestion(
            "3",
            new NormalizedRectangle(0.10, 0.10, 0.80, 0.80));
        using (var page = CreateWhitePage(PageWidth, PageHeight))
        using (Graphics graphics = Graphics.FromImage(page))
        using (var pen = new Pen(Color.FromArgb(22, 22, 22), 2.0f))
        {
            PrepareGraphics(graphics);

            // A connected 3x2 table. Its horizontal strokes are long enough
            // to resemble blanks, but paired vertical junctions must reject
            // them.
            int[] columns = { 250, 370, 490, 610 };
            int[] rows = { 130, 220, 310 };
            foreach (int x in columns)
            {
                graphics.DrawLine(pen, x, rows[0], x, rows[rows.Length - 1]);
            }
            foreach (int y in rows)
            {
                graphics.DrawLine(
                    pen,
                    columns[0],
                    y,
                    columns[columns.Length - 1],
                    y);
            }

            // Nearly the full question width: this is a section separator,
            // not an answer underline.
            graphics.DrawLine(pen, 110, 390, 890, 390);

            string path = Path.Combine(
                outputDirectory,
                "table-and-divider-negative.png");
            page.Save(path, ImageFormat.Png);

            AnswerAreaDetectionResult result =
                AnswerAreaDetector.Detect(page, question);
            Assert(
                result.UnderlineCount == 0,
                "Table rules and a full-width divider must not be answer " +
                "underlines. Counts: underline=" +
                result.UnderlineCount + ", box=" +
                result.BoxCount + ", parenthesis=" +
                result.ParenthesisCount + ", total=" +
                result.AnswerAreas.Count + ", bounds=" +
                String.Join(
                    " | ",
                    result.AnswerAreas.Select(item =>
                        item.Notes + ":" +
                        item.Bounds.X.ToString("0.000") + "," +
                        item.Bounds.Y.ToString("0.000") + "," +
                        item.Bounds.Width.ToString("0.000") + "," +
                        item.Bounds.Height.ToString("0.000"))
                    .ToArray()) +
                ".");
            Assert(
                result.BoxCount == 0,
                "A connected table/grid must not be treated as an empty box.");
            Assert(
                result.ParenthesisCount == 0,
                "Table/grid strokes must not form a parenthesis answer area.");
            Assert(
                result.AnswerAreas.Count == 0,
                "Table and divider negative page must produce no answer areas.");
        }
    }

    private static void TestStraightNarrowStrokesAreIgnored(
        string outputDirectory)
    {
        const int width = 600;
        const int height = 260;
        var question = CreateQuestion(
            "2b",
            new NormalizedRectangle(0.10, 0.10, 0.80, 0.80));
        using (var page = CreateWhitePage(width, height))
        using (Graphics graphics = Graphics.FromImage(page))
        using (var pen = new Pen(Color.FromArgb(20, 20, 20), 2.0f))
        {
            PrepareGraphics(graphics);
            graphics.DrawLine(pen, 205, 96, 205, 142);
            graphics.DrawLine(pen, 275, 96, 275, 142);

            string path = Path.Combine(
                outputDirectory,
                "straight-strokes-negative.png");
            page.Save(path, ImageFormat.Png);

            AnswerAreaDetectionResult result =
                AnswerAreaDetector.Detect(page, question);
            Assert(
                result.ParenthesisCount == 0,
                "Two straight narrow strokes must not be treated as " +
                "an empty parenthesis pair.");
            Assert(
                result.AnswerAreas.Count == 0,
                "Straight-stroke negative page must produce no answer area.");
        }
    }

    private static QuestionRegion CreateQuestion(
        string number,
        NormalizedRectangle bounds)
    {
        return new QuestionRegion
        {
            Number = number,
            DisplayName = "Question " + number,
            SortOrder = 1,
            Bounds = bounds,
            Enabled = true,
            EvaluationMode = QuestionEvaluationMode.Auto
        };
    }

    private static Bitmap CreateWhitePage(int width, int height)
    {
        var bitmap = new Bitmap(
            width,
            height,
            PixelFormat.Format24bppRgb);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.White);
        }
        return bitmap;
    }

    private static void PrepareGraphics(Graphics graphics)
    {
        graphics.SmoothingMode = SmoothingMode.None;
        graphics.PixelOffsetMode = PixelOffsetMode.None;
        graphics.CompositingQuality = CompositingQuality.HighSpeed;
    }

    private static void DrawParenthesisPair(
        Graphics graphics,
        Pen pen,
        int left,
        int top,
        int totalWidth,
        int height)
    {
        const int glyphWidth = 22;
        graphics.DrawArc(
            pen,
            left,
            top,
            glyphWidth,
            height,
            90,
            180);
        graphics.DrawArc(
            pen,
            left + totalWidth - glyphWidth,
            top,
            glyphWidth,
            height,
            270,
            180);
    }

    private static void AssertContainsExactlyOne(
        AnswerAreaDetectionResult result,
        double x,
        double y,
        string label)
    {
        int matches = result.AnswerAreas.Count(
            item =>
                item.Bounds.X <= x &&
                item.Bounds.Right >= x &&
                item.Bounds.Y <= y &&
                item.Bounds.Bottom >= y);
        Assert(
            matches == 1,
            "Expected exactly one " + label +
            " area at its full-page normalized center, got " +
            matches + ".");
    }

    private static bool IsInside(
        NormalizedRectangle inner,
        NormalizedRectangle outer)
    {
        const double tolerance = 0.000001;
        return inner.X >= outer.X - tolerance &&
            inner.Y >= outer.Y - tolerance &&
            inner.Right <= outer.Right + tolerance &&
            inner.Bottom <= outer.Bottom + tolerance;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
