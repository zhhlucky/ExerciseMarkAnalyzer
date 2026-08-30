using ExerciseMarkAnalyzer.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;

internal static class QuestionEvaluationModeRegression
{
    private const int PageWidth = 960;
    private const int PageHeight = 480;

    private static readonly Color TeacherRed =
        Color.FromArgb(214, 39, 52);

    public static int Main(string[] args)
    {
        string outputDirectory = args.Length > 0
            ? Path.GetFullPath(args[0])
            : null;
        if (!String.IsNullOrWhiteSpace(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        try
        {
            TestMultipleAnswerAreas(outputDirectory);
            TestAnswerAreaBoundaries();
            TestBetweenAreaWholeQuestionGuard(outputDirectory);
            TestStatisticsCountParentsOnly();
            TestWholeQuestion(outputDirectory);
            Console.WriteLine(
                "question-modes=PASS; multi-blank=3; " +
                "per-blank=independent; aggregate=incorrect>unknown>correct; " +
                "zero-area=unknown; foreign-child=ignored; " +
                "gap-error=whole-guard; statistics=parent-only; " +
                "whole-question=any-error; outside-error=ignored");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void TestMultipleAnswerAreas(string outputDirectory)
    {
        QuestionRegion parent = CreateMultipleAnswerQuestion();
        Assert(
            parent.EvaluationMode ==
                QuestionEvaluationMode.MultipleAnswerAreas,
            "The fill-in question must use MultipleAnswerAreas.");
        Assert(
            parent.AnswerAreas != null &&
                parent.AnswerAreas.Count == 3,
            "The fill-in question must retain all three answer areas.");

        for (int index = 0; index < parent.AnswerAreas.Count; index++)
        {
            QuestionRegion area = parent.AnswerAreas[index];
            Assert(area.IsAnswerArea, "Every child must be an answer area.");
            Assert(
                String.Equals(
                    area.ParentQuestionId,
                    parent.Id,
                    StringComparison.Ordinal),
                "Every answer area must retain its parent question id.");
        }

        using (Bitmap mixed = CreateFillInPage(
            drawTickInSecond: true,
            drawCrossInThird: true))
        {
            IList<QuestionResult> results =
                QuestionEvaluationService.Evaluate(mixed, parent);
            Assert(
                results.Count == 4,
                "Three answer-area rows plus one parent row were expected.");
            IList<QuestionResult> areaResults =
                new List<QuestionResult>
                {
                    results[0],
                    results[1],
                    results[2]
                };
            AssertDecision(
                areaResults[0],
                QuestionDecision.Correct,
                "blank answer area");
            AssertDecision(
                areaResults[1],
                QuestionDecision.Correct,
                "ticked answer area");
            AssertDecision(
                areaResults[2],
                QuestionDecision.Incorrect,
                "crossed answer area");
            AssertAnswerAreaMetadata(areaResults, parent);

            QuestionResult aggregate = results[3];
            AssertParentIdentity(aggregate, parent);
            AssertDecision(
                aggregate,
                QuestionDecision.Incorrect,
                "mixed three-blank parent");
            SaveDiagnostic(
                mixed,
                outputDirectory,
                "multi-blank-mixed.png");
        }

        using (Bitmap allCorrect = CreateFillInPage(
            drawTickInSecond: true,
            drawCrossInThird: false))
        {
            IList<QuestionResult> results =
                QuestionEvaluationService.Evaluate(allCorrect, parent);
            Assert(
                results.Count == 4,
                "All-correct evaluation must still emit three areas and parent.");
            AssertDecision(
                results[0],
                QuestionDecision.Correct,
                "all-correct first answer area");
            AssertDecision(
                results[1],
                QuestionDecision.Correct,
                "all-correct second answer area");
            AssertDecision(
                results[2],
                QuestionDecision.Correct,
                "all-correct third answer area");
            AssertDecision(
                results[3],
                QuestionDecision.Correct,
                "all-correct three-blank parent");
        }

        IList<QuestionResult> unknownOnly =
            CreateManualAreaResults(
                parent,
                QuestionDecision.Correct,
                QuestionDecision.Unknown,
                QuestionDecision.Correct);
        AssertDecision(
            QuestionEvaluationService.Aggregate(parent, unknownOnly),
            QuestionDecision.Unknown,
            "unknown priority");

        IList<QuestionResult> incorrectAndUnknown =
            CreateManualAreaResults(
                parent,
                QuestionDecision.Unknown,
                QuestionDecision.Incorrect,
                QuestionDecision.Correct);
        AssertDecision(
            QuestionEvaluationService.Aggregate(
                parent,
                incorrectAndUnknown),
            QuestionDecision.Incorrect,
            "incorrect priority over unknown");
    }

    private static void TestAnswerAreaBoundaries()
    {
        var noAreaParent = new QuestionRegion
        {
            Id = "no-area-parent",
            Number = "8",
            DisplayName = "第8题",
            SortOrder = 8,
            Enabled = true,
            EvaluationMode =
                QuestionEvaluationMode.MultipleAnswerAreas,
            Bounds = new NormalizedRectangle(0.10, 0.10, 0.80, 0.70)
        };
        using (Bitmap blank = CreatePaper())
        {
            IList<QuestionResult> results =
                QuestionEvaluationService.Evaluate(
                    blank,
                    noAreaParent);
            Assert(
                results.Count == 1,
                "Missing answer areas must emit one unresolved parent row.");
            AssertParentIdentity(results[0], noAreaParent);
            AssertDecision(
                results[0],
                QuestionDecision.Unknown,
                "explicit multi-blank with zero valid answer areas");
        }

        QuestionRegion parent = CreateMultipleAnswerQuestion();
        IList<QuestionResult> ownCorrect =
            CreateManualAreaResults(
                parent,
                QuestionDecision.Correct);
        var foreignIncorrect = new QuestionResult
        {
            QuestionId = "foreign-child",
            QuestionNumber = "99-1",
            ParentQuestionId = "foreign-parent",
            IsAnswerArea = true,
            Confidence = 0.96,
            MarkKind = RedMarkKind.Cross
        };
        foreignIncorrect.SetAutomaticDecision(
            QuestionDecision.Incorrect);
        ownCorrect.Add(foreignIncorrect);

        QuestionResult isolated =
            QuestionEvaluationService.Aggregate(
                parent,
                ownCorrect);
        AssertDecision(
            isolated,
            QuestionDecision.Correct,
            "foreign child must not affect this parent");
    }

    private static void TestWholeQuestion(string outputDirectory)
    {
        var question = new QuestionRegion
        {
            Id = "drawing-question",
            Number = "12",
            DisplayName = "第12题（画图）",
            SortOrder = 12,
            Enabled = true,
            EvaluationMode = QuestionEvaluationMode.WholeQuestion,
            Bounds = new NormalizedRectangle(0.10, 0.12, 0.74, 0.72)
        };

        using (Bitmap correct = CreateDrawingPage(
            includeInsideCross: false,
            includeOutsideCross: false))
        {
            IList<QuestionResult> results =
                QuestionEvaluationService.Evaluate(correct, question);
            Assert(
                results.Count == 1 && !results[0].IsAnswerArea,
                "WholeQuestion must emit exactly one parent result.");
            QuestionResult result = results[0];
            AssertDecision(
                result,
                QuestionDecision.Correct,
                "whole drawing with a correct tick");
        }

        using (Bitmap errorInside = CreateDrawingPage(
            includeInsideCross: true,
            includeOutsideCross: false))
        {
            IList<QuestionResult> results =
                QuestionEvaluationService.Evaluate(errorInside, question);
            Assert(
                results.Count == 1,
                "WholeQuestion with an error must remain one result.");
            QuestionResult result = results[0];
            AssertDecision(
                result,
                QuestionDecision.Incorrect,
                "whole drawing with one error inside its range");
            SaveDiagnostic(
                errorInside,
                outputDirectory,
                "whole-question-inside-error.png");
        }

        using (Bitmap errorOutside = CreateDrawingPage(
            includeInsideCross: false,
            includeOutsideCross: true))
        {
            IList<QuestionResult> results =
                QuestionEvaluationService.Evaluate(errorOutside, question);
            Assert(
                results.Count == 1,
                "Outside marks must not split a WholeQuestion result.");
            QuestionResult result = results[0];
            AssertDecision(
                result,
                QuestionDecision.Correct,
                "error outside the drawing question range");
        }
    }

    private static void TestBetweenAreaWholeQuestionGuard(
        string outputDirectory)
    {
        QuestionRegion parent = CreateMultipleAnswerQuestion();
        using (Bitmap page = CreateBetweenAreaErrorPage())
        {
            IList<QuestionResult> results =
                QuestionEvaluationService.Evaluate(page, parent);
            Assert(
                results.Count == 4,
                "Gap-error evaluation must emit three children and one parent.");
            for (int index = 0; index < 3; index++)
            {
                AssertDecision(
                    results[index],
                    QuestionDecision.Correct,
                    "gap error must not contaminate answer area " +
                    (index + 1));
            }

            QuestionResult aggregate = results[3];
            AssertDecision(
                aggregate,
                QuestionDecision.Incorrect,
                "cross between answer areas must fail the parent question");
            Assert(
                aggregate.WholeQuestionGuardDecision ==
                    QuestionDecision.Incorrect,
                "The whole-question guard did not record the between-area cross.");
            Assert(
                aggregate.WholeQuestionGuardMarkKind !=
                    RedMarkKind.None &&
                aggregate.WholeQuestionGuardMarkKind !=
                    RedMarkKind.Unknown,
                "The whole-question guard did not retain its error mark kind.");
            SaveDiagnostic(
                page,
                outputDirectory,
                "multi-blank-between-area-error.png");
        }
    }

    private static void TestStatisticsCountParentsOnly()
    {
        QuestionRegion parent = CreateMultipleAnswerQuestion();
        IList<QuestionResult> results;
        using (Bitmap page = CreateFillInPage(
            drawTickInSecond: true,
            drawCrossInThird: true))
        {
            results = QuestionEvaluationService.Evaluate(
                page,
                parent);
        }

        var project = new BatchProject
        {
            Name = "多空题统计回归",
            Template = new TemplateDefinition
            {
                Name = "多空题模板",
                Questions = new List<QuestionRegion> { parent }
            },
            StudentPages = new List<StudentPage>
            {
                new StudentPage
                {
                    Id = "student-one",
                    StudentName = "测试学生",
                    Status = PageProcessingStatus.Completed,
                    QuestionResults = results.ToList()
                }
            }
        };

        StatisticsSnapshot snapshot =
            StatisticsService.Calculate(project);
        Assert(
            snapshot.QuestionCount == 1,
            "QuestionCount must count the logical parent question only.");
        Assert(
            snapshot.QuestionSummaries.Count == 4,
            "QuestionSummaries must contain one parent and three answer areas.");
        Assert(
            snapshot.QuestionSummaries.Count(item =>
                !item.IsAnswerArea &&
                String.Equals(
                    item.QuestionId,
                    parent.Id,
                    StringComparison.Ordinal)) == 1,
            "QuestionSummaries must contain exactly one parent row.");
        Assert(
            snapshot.QuestionSummaries.Count(item =>
                item.IsAnswerArea &&
                String.Equals(
                    item.ParentQuestionId,
                    parent.Id,
                    StringComparison.Ordinal)) == 3,
            "QuestionSummaries must contain all three child rows.");
        QuestionSummary parentSummary =
            snapshot.QuestionSummaries.Single(item =>
                !item.IsAnswerArea);
        Assert(
            parentSummary.EvaluatedCount == 1 &&
                parentSummary.CorrectCount == 0 &&
                parentSummary.IncorrectCount == 1,
            "The parent summary must carry the logical question decision.");
        List<QuestionSummary> childSummaries =
            snapshot.QuestionSummaries
                .Where(item => item.IsAnswerArea)
                .ToList();
        Assert(
            childSummaries.All(item =>
                item.EvaluatedCount == 1) &&
                childSummaries.Sum(item =>
                    item.CorrectCount) == 2 &&
                childSummaries.Sum(item =>
                    item.IncorrectCount) == 1,
            "Child summaries must preserve the two-correct/one-error detail.");

        Assert(
            snapshot.StudentSummaries.Count == 1,
            "Exactly one student summary was expected.");
        StudentSummary student =
            snapshot.StudentSummaries[0];
        Assert(
            student.TotalQuestions == 1 &&
                student.EvaluatedCount == 1,
            "Student totals must count the logical parent only.");
        Assert(
            student.CorrectCount == 0 &&
                student.IncorrectCount == 1 &&
                student.UnresolvedCount == 0,
            "Student correct/error counts must use only the parent result.");

        Assert(
            snapshot.TopErrorQuestions.Count == 1,
            "The one incorrect parent must be the only TOP error row.");
        Assert(
            !snapshot.TopErrorQuestions[0].IsAnswerArea &&
                String.Equals(
                    snapshot.TopErrorQuestions[0].QuestionId,
                    parent.Id,
                    StringComparison.Ordinal),
            "TOP errors must exclude answer-area detail rows.");
    }

    private static QuestionRegion CreateMultipleAnswerQuestion()
    {
        var parent = new QuestionRegion
        {
            Id = "fill-parent",
            Number = "7",
            DisplayName = "第7题",
            SortOrder = 7,
            Enabled = true,
            EvaluationMode =
                QuestionEvaluationMode.MultipleAnswerAreas,
            Bounds = new NormalizedRectangle(0.05, 0.18, 0.90, 0.58)
        };
        parent.AnswerAreas.Add(CreateAnswerArea(
            parent.Id,
            "fill-parent-a1",
            "7-1",
            0,
            new NormalizedRectangle(0.10, 0.30, 0.22, 0.30)));
        parent.AnswerAreas.Add(CreateAnswerArea(
            parent.Id,
            "fill-parent-a2",
            "7-2",
            1,
            new NormalizedRectangle(0.39, 0.30, 0.22, 0.30)));
        parent.AnswerAreas.Add(CreateAnswerArea(
            parent.Id,
            "fill-parent-a3",
            "7-3",
            2,
            new NormalizedRectangle(0.68, 0.30, 0.22, 0.30)));
        return parent;
    }

    private static QuestionRegion CreateAnswerArea(
        string parentId,
        string id,
        string number,
        int sortOrder,
        NormalizedRectangle bounds)
    {
        return new QuestionRegion
        {
            Id = id,
            Number = number,
            DisplayName = number,
            SortOrder = sortOrder,
            Enabled = true,
            EvaluationMode = QuestionEvaluationMode.Auto,
            Bounds = bounds,
            ParentQuestionId = parentId,
            IsAnswerArea = true
        };
    }

    private static IList<QuestionResult> CreateManualAreaResults(
        QuestionRegion parent,
        params QuestionDecision[] decisions)
    {
        var results = new List<QuestionResult>();
        for (int index = 0; index < decisions.Length; index++)
        {
            QuestionRegion area = parent.AnswerAreas[index];
            var result = new QuestionResult
            {
                QuestionId = area.Id,
                QuestionNumber = area.Number,
                ParentQuestionId = parent.Id,
                IsAnswerArea = true,
                Confidence = decisions[index] == QuestionDecision.Unknown
                    ? 0.20
                    : 0.95
            };
            result.SetAutomaticDecision(decisions[index]);
            results.Add(result);
        }
        return results;
    }

    private static void AssertAnswerAreaMetadata(
        IList<QuestionResult> results,
        QuestionRegion parent)
    {
        Assert(
            results != null &&
                results.Count == parent.AnswerAreas.Count,
            "Answer-area result count did not match the configured areas.");
        for (int index = 0; index < results.Count; index++)
        {
            QuestionResult result = results[index];
            QuestionRegion area = parent.AnswerAreas[index];
            Assert(
                result.IsAnswerArea,
                "Child result must be marked as an answer area.");
            Assert(
                String.Equals(
                    result.ParentQuestionId,
                    parent.Id,
                    StringComparison.Ordinal),
                "Child result lost its parent question id.");
            Assert(
                String.Equals(
                    result.QuestionId,
                    area.Id,
                    StringComparison.Ordinal),
                "Child result order/id did not match the configured area.");
        }
    }

    private static Bitmap CreateFillInPage(
        bool drawTickInSecond,
        bool drawCrossInThird)
    {
        Bitmap bitmap = CreatePaper();
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            ConfigureGraphics(graphics);
            using (var black = new Pen(Color.FromArgb(60, 60, 60), 2.0f))
            {
                DrawAnswerScaffold(graphics, black, 0.10, 0.30, 0.22, 0.30);
                DrawAnswerScaffold(graphics, black, 0.39, 0.30, 0.22, 0.30);
                DrawAnswerScaffold(graphics, black, 0.68, 0.30, 0.22, 0.30);
            }
            using (var red = new Pen(
                TeacherRed,
                5.0f))
            {
                red.StartCap = LineCap.Round;
                red.EndCap = LineCap.Round;
                red.LineJoin = LineJoin.Round;
                if (drawTickInSecond)
                {
                    DrawTick(graphics, red, 482, 249, 54);
                }
                if (drawCrossInThird)
                {
                    DrawCross(graphics, red, 759, 244, 54);
                }
            }
        }
        return bitmap;
    }

    private static Bitmap CreateDrawingPage(
        bool includeInsideCross,
        bool includeOutsideCross)
    {
        Bitmap bitmap = CreatePaper();
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            ConfigureGraphics(graphics);
            using (var black = new Pen(Color.FromArgb(45, 45, 45), 3.0f))
            {
                graphics.DrawRectangle(black, 190, 150, 235, 145);
                graphics.DrawEllipse(black, 235, 184, 55, 55);
                graphics.DrawLine(black, 425, 220, 590, 150);
                graphics.DrawLine(black, 425, 220, 590, 295);
                graphics.DrawLine(black, 590, 150, 590, 295);
            }
            using (var red = new Pen(TeacherRed, 5.0f))
            {
                red.StartCap = LineCap.Round;
                red.EndCap = LineCap.Round;
                red.LineJoin = LineJoin.Round;
                DrawTick(graphics, red, 260, 118, 50);
                if (includeInsideCross)
                {
                    DrawCross(graphics, red, 690, 330, 58);
                }
                if (includeOutsideCross)
                {
                    DrawCross(graphics, red, 910, 330, 52);
                }
            }
        }
        return bitmap;
    }

    private static Bitmap CreateBetweenAreaErrorPage()
    {
        Bitmap bitmap = CreateFillInPage(
            drawTickInSecond: true,
            drawCrossInThird: false);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            ConfigureGraphics(graphics);
            using (var red = new Pen(TeacherRed, 5.0f))
            {
                red.StartCap = LineCap.Round;
                red.EndCap = LineCap.Round;
                red.LineJoin = LineJoin.Round;
                // The first area ends at x=307 and the second begins at
                // x=374, so this complete cross is inside the logical
                // question but outside every configured answer area.
                DrawCross(graphics, red, 341, 220, 40);
            }
        }
        return bitmap;
    }

    private static Bitmap CreatePaper()
    {
        var bitmap = new Bitmap(
            PageWidth,
            PageHeight,
            System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.FromArgb(250, 249, 245));
        }
        return bitmap;
    }

    private static void ConfigureGraphics(Graphics graphics)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    private static void DrawAnswerScaffold(
        Graphics graphics,
        Pen pen,
        double x,
        double y,
        double width,
        double height)
    {
        Rectangle rectangle = ToPixelRectangle(
            new NormalizedRectangle(x, y, width, height));
        int middleY = rectangle.Top + rectangle.Height / 2;
        graphics.DrawLine(
            pen,
            rectangle.Left + 16,
            middleY + 38,
            rectangle.Right - 16,
            middleY + 38);
        graphics.DrawArc(
            pen,
            rectangle.Left + 5,
            rectangle.Top + 12,
            18,
            rectangle.Height - 24,
            90,
            180);
        graphics.DrawArc(
            pen,
            rectangle.Right - 23,
            rectangle.Top + 12,
            18,
            rectangle.Height - 24,
            270,
            180);
    }

    private static void DrawTick(
        Graphics graphics,
        Pen pen,
        float centerX,
        float centerY,
        float size)
    {
        graphics.DrawLines(
            pen,
            new[]
            {
                new PointF(centerX - size * 0.48f, centerY),
                new PointF(
                    centerX - size * 0.13f,
                    centerY + size * 0.34f),
                new PointF(
                    centerX + size * 0.52f,
                    centerY - size * 0.43f)
            });
    }

    private static void DrawCross(
        Graphics graphics,
        Pen pen,
        float centerX,
        float centerY,
        float size)
    {
        float half = size * 0.5f;
        graphics.DrawLine(
            pen,
            centerX - half,
            centerY - half,
            centerX + half,
            centerY + half);
        graphics.DrawLine(
            pen,
            centerX + half,
            centerY - half,
            centerX - half,
            centerY + half);
    }

    private static Rectangle ToPixelRectangle(
        NormalizedRectangle rectangle)
    {
        int left = (int)Math.Round(rectangle.X * PageWidth);
        int top = (int)Math.Round(rectangle.Y * PageHeight);
        int right = (int)Math.Round(rectangle.Right * PageWidth);
        int bottom = (int)Math.Round(rectangle.Bottom * PageHeight);
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    private static void AssertParentIdentity(
        QuestionResult result,
        QuestionRegion parent)
    {
        Assert(result != null, "Aggregate result must not be null.");
        Assert(
            String.Equals(
                result.QuestionId,
                parent.Id,
                StringComparison.Ordinal),
            "Aggregate result must use the parent question id.");
        Assert(
            String.Equals(
                result.QuestionNumber,
                parent.Number,
                StringComparison.Ordinal),
            "Aggregate result must use the parent question number.");
    }

    private static void AssertDecision(
        QuestionResult result,
        QuestionDecision expected,
        string context)
    {
        Assert(result != null, context + ": result was null.");
        if (result.Decision != expected)
        {
            throw new InvalidOperationException(String.Format(
                CultureInfo.InvariantCulture,
                "{0}: expected {1}, got {2}; mark={3}; confidence={4:F3}; " +
                "note={5}",
                context,
                expected,
                result.Decision,
                result.MarkKind,
                result.Confidence,
                result.RecognitionNote ?? String.Empty));
        }
        Assert(
            result.IsResolved == (expected != QuestionDecision.Unknown),
            context + ": IsResolved did not match the decision.");
        if (expected != QuestionDecision.Unknown)
        {
            Assert(
                result.IsCorrect ==
                    (expected == QuestionDecision.Correct),
                context + ": IsCorrect did not match the decision.");
        }
    }

    private static void SaveDiagnostic(
        Bitmap bitmap,
        string outputDirectory,
        string fileName)
    {
        if (String.IsNullOrWhiteSpace(outputDirectory))
        {
            return;
        }
        bitmap.Save(
            Path.Combine(outputDirectory, fileName),
            System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
