using ExerciseMarkAnalyzer.Core;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static class HundredBatchSmoke
{
    private const int Concurrency = 4;
    private const double UiAlignmentThreshold = 0.45;
    private const int ConsensusMaximumSamples = 32;
    private const int ConsensusDilationRadius = 1;
    private const double DefaultConsensusStableFraction = 0.85;
    private const double QuestionLocalizationIouThreshold = 0.20;

    private sealed class ExpectedItem
    {
        public string Page;
        public string Question;
        public string Mark;
        public bool IsCorrect;
        public NormalizedRectangle Bounds;
        public double MarkX;
        public double MarkY;
    }

    private sealed class ActualItem
    {
        public string Page;
        public string Question;
        public string ExpectedMark;
        public bool ExpectedCorrect;
        public bool IsResolved;
        public bool ActualCorrect;
        public RedMarkKind ActualMark;
        public double Confidence;
        public int RedPixelCount;
        public Rectangle RedBounds;
        public string DiagnosticCropPath;
        public double ExpectedMarkX;
        public double ExpectedMarkY;
    }

    private sealed class PageProbe
    {
        public PageProbe()
        {
            Items = new List<ActualItem>();
        }

        public StudentPage StudentPage;
        public List<ActualItem> Items;
        public bool CoreAlignmentSucceeded;
        public bool UiAlignmentSucceeded;
        public double AlignmentConfidence;
        public int Rotation;
        public string AlignedImagePath;
        public List<NormalizedRectangle> PerPageQuestionBounds;
        public long AlignmentMilliseconds;
        public long ClassificationMilliseconds;
        public long ElapsedMilliseconds;
        public int PageArtworkStablePixels;
        public int PageArtworkCandidateComponents;
        public int PageArtworkStableComponents;
        public long PageArtworkElapsedMs;
        public string Error;
    }

    private sealed class AnchorGeometryMetrics
    {
        public int Matched;
        public double BoundaryMeanAbsoluteError;
        public double BoundaryMaximumAbsoluteError;
        public double BoundaryMeanAbsolutePixels;
        public double BoundaryMaximumAbsolutePixels;
        public double MeanIntersectionOverUnion;
    }

    [DataContract]
    private sealed class QuestionReport
    {
        [DataMember(Order = 1)]
        public string Question { get; set; }

        [DataMember(Order = 2)]
        public int ExpectedCorrect { get; set; }

        [DataMember(Order = 3)]
        public int ExpectedIncorrect { get; set; }

        [DataMember(Order = 4)]
        public int ActualCorrect { get; set; }

        [DataMember(Order = 5)]
        public int ActualIncorrect { get; set; }

        [DataMember(Order = 6)]
        public int Unresolved { get; set; }

        [DataMember(Order = 7)]
        public int DecisionMismatches { get; set; }

        [DataMember(Order = 8)]
        public bool StatisticsMatch { get; set; }

        [DataMember(Order = 9)]
        public bool InternalStatisticsMatch { get; set; }

        [DataMember(Order = 10)]
        public int NoMarkCases { get; set; }

        [DataMember(Order = 11)]
        public int NoMarkFalsePositives { get; set; }

        [DataMember(Order = 12)]
        public double NoMarkFalsePositiveRate { get; set; }

        [DataMember(Order = 13)]
        public int TickCases { get; set; }

        [DataMember(Order = 14)]
        public int TickCorrectDecisions { get; set; }

        [DataMember(Order = 15)]
        public int TickDetectedAsTick { get; set; }

        [DataMember(Order = 16)]
        public int TickMismatches { get; set; }
    }

    [DataContract]
    private sealed class MarkReport
    {
        public MarkReport()
        {
            ActualMarks = new List<string>();
        }

        [DataMember(Order = 1)]
        public string ExpectedMark { get; set; }

        [DataMember(Order = 2)]
        public int Cases { get; set; }

        [DataMember(Order = 3)]
        public int ExpectedCorrect { get; set; }

        [DataMember(Order = 4)]
        public int ActualCorrect { get; set; }

        [DataMember(Order = 5)]
        public int ActualIncorrect { get; set; }

        [DataMember(Order = 6)]
        public int Unresolved { get; set; }

        [DataMember(Order = 7)]
        public int DecisionMismatches { get; set; }

        [DataMember(Order = 8)]
        public List<string> ActualMarks { get; set; }
    }

    [DataContract]
    private sealed class QuestionMarkReport
    {
        public QuestionMarkReport()
        {
            ActualMarks = new List<string>();
        }

        [DataMember(Order = 1)]
        public string Question { get; set; }

        [DataMember(Order = 2)]
        public string ExpectedMark { get; set; }

        [DataMember(Order = 3)]
        public int Cases { get; set; }

        [DataMember(Order = 4)]
        public int ExpectedCorrect { get; set; }

        [DataMember(Order = 5)]
        public int ActualCorrect { get; set; }

        [DataMember(Order = 6)]
        public int ActualIncorrect { get; set; }

        [DataMember(Order = 7)]
        public int Unresolved { get; set; }

        [DataMember(Order = 8)]
        public int DecisionMatches { get; set; }

        [DataMember(Order = 9)]
        public int DecisionMismatches { get; set; }

        [DataMember(Order = 10)]
        public List<string> ActualMarks { get; set; }
    }

    [DataContract]
    private sealed class ItemDecisionReport
    {
        [DataMember(Order = 1)]
        public string Page { get; set; }

        [DataMember(Order = 2)]
        public string Question { get; set; }

        [DataMember(Order = 3)]
        public string ExpectedMark { get; set; }

        [DataMember(Order = 4)]
        public bool ExpectedCorrect { get; set; }

        [DataMember(Order = 5)]
        public bool IsResolved { get; set; }

        [DataMember(Order = 6)]
        public bool ActualCorrect { get; set; }

        [DataMember(Order = 7)]
        public string ActualMark { get; set; }

        [DataMember(Order = 8)]
        public bool DecisionMismatch { get; set; }
    }

    [DataContract]
    private sealed class PageAlignmentReport
    {
        [DataMember(Order = 1)]
        public string Page { get; set; }

        [DataMember(Order = 2)]
        public bool CoreSucceeded { get; set; }

        [DataMember(Order = 3)]
        public bool UiSucceeded { get; set; }

        [DataMember(Order = 4)]
        public double Confidence { get; set; }
    }

    [DataContract]
    private sealed class StressReport
    {
        public StressReport()
        {
            Questions = new List<QuestionReport>();
            Marks = new List<MarkReport>();
            Errors = new List<string>();
            Q10NoneActualMarks = new List<string>();
            QuestionLocalizationDetails = new List<string>();
            QuestionAnchorDetails = new List<string>();
            TickFailureDiagnostics = new List<string>();
            QuestionMarks = new List<QuestionMarkReport>();
            PerPageAnchorDetails = new List<string>();
            ItemDecisions = new List<ItemDecisionReport>();
            PageAlignments = new List<PageAlignmentReport>();
        }

        [DataMember(Order = 1)]
        public DateTime GeneratedUtc { get; set; }

        [DataMember(Order = 2)]
        public int Concurrency { get; set; }

        [DataMember(Order = 3)]
        public int ExpectedPages { get; set; }

        [DataMember(Order = 4)]
        public int ImportedPages { get; set; }

        [DataMember(Order = 5)]
        public int ProcessedPages { get; set; }

        [DataMember(Order = 6)]
        public int CoreAlignmentSuccesses { get; set; }

        [DataMember(Order = 7)]
        public int UiAlignmentSuccesses { get; set; }

        [DataMember(Order = 8)]
        public int PipelineFailures { get; set; }

        [DataMember(Order = 9)]
        public int ExpectedItems { get; set; }

        [DataMember(Order = 10)]
        public int DecisionMismatches { get; set; }

        [DataMember(Order = 11)]
        public int UnresolvedItems { get; set; }

        [DataMember(Order = 12)]
        public int StatisticsMismatchQuestions { get; set; }

        [DataMember(Order = 13)]
        public int Q10NoMarkCases { get; set; }

        [DataMember(Order = 14)]
        public int Q10NoMarkFalsePositives { get; set; }

        [DataMember(Order = 15)]
        public int Q10NoMarkUnresolved { get; set; }

        [DataMember(Order = 16)]
        public double Q10NoMarkFalsePositiveRate { get; set; }

        [DataMember(Order = 17)]
        public long ImportMilliseconds { get; set; }

        [DataMember(Order = 18)]
        public long AlignmentAndClassificationMilliseconds { get; set; }

        [DataMember(Order = 19)]
        public long StatisticsMilliseconds { get; set; }

        [DataMember(Order = 20)]
        public long TotalMilliseconds { get; set; }

        [DataMember(Order = 21)]
        public double PagesPerSecond { get; set; }

        [DataMember(Order = 22)]
        public double AveragePageMilliseconds { get; set; }

        [DataMember(Order = 23)]
        public long P95PageMilliseconds { get; set; }

        [DataMember(Order = 24)]
        public double PeakWorkingSetMegabytes { get; set; }

        [DataMember(Order = 25)]
        public double ProcessorTimeSeconds { get; set; }

        [DataMember(Order = 26)]
        public int StatisticsAnomalies { get; set; }

        [DataMember(Order = 27)]
        public bool StructuralTargetPassed { get; set; }

        [DataMember(Order = 28)]
        public bool StrictTargetPassed { get; set; }

        [DataMember(Order = 29)]
        public List<QuestionReport> Questions { get; set; }

        [DataMember(Order = 30)]
        public List<string> Q10NoneActualMarks { get; set; }

        [DataMember(Order = 31)]
        public List<string> Errors { get; set; }

        [DataMember(Order = 32)]
        public int InternalStatisticsMismatchQuestions { get; set; }

        [DataMember(Order = 33)]
        public double MinimumAlignmentConfidence { get; set; }

        [DataMember(Order = 34)]
        public double AverageAlignmentConfidence { get; set; }

        [DataMember(Order = 35)]
        public double MaximumAlignmentConfidence { get; set; }

        [DataMember(Order = 36)]
        public List<MarkReport> Marks { get; set; }

        [DataMember(Order = 37)]
        public long AlignmentMilliseconds { get; set; }

        [DataMember(Order = 38)]
        public long ConsensusMilliseconds { get; set; }

        [DataMember(Order = 39)]
        public long ClassificationMilliseconds { get; set; }

        [DataMember(Order = 40)]
        public bool ConsensusMaskBuilt { get; set; }

        [DataMember(Order = 41)]
        public double ConsensusStableFraction { get; set; }

        [DataMember(Order = 42)]
        public int ConsensusMaximumSamples { get; set; }

        [DataMember(Order = 43)]
        public int ConsensusDilationRadius { get; set; }

        [DataMember(Order = 44)]
        public int ConsensusCandidateImages { get; set; }

        [DataMember(Order = 45)]
        public int ConsensusSelectedSamples { get; set; }

        [DataMember(Order = 46)]
        public int ConsensusAcceptedSamples { get; set; }

        [DataMember(Order = 47)]
        public int ConsensusStablePixels { get; set; }

        [DataMember(Order = 48)]
        public int ConsensusWidth { get; set; }

        [DataMember(Order = 49)]
        public int ConsensusHeight { get; set; }

        [DataMember(Order = 50)]
        public int QuestionLocalizationExpected { get; set; }

        [DataMember(Order = 51)]
        public int QuestionLocalizationDetected { get; set; }

        [DataMember(Order = 52)]
        public int QuestionLocalizationMatched { get; set; }

        [DataMember(Order = 53)]
        public double QuestionLocalizationRate { get; set; }

        [DataMember(Order = 54)]
        public double QuestionDetectionConfidence { get; set; }

        [DataMember(Order = 55)]
        public int QuestionDetectionColumns { get; set; }

        [DataMember(Order = 56)]
        public List<string> QuestionLocalizationDetails { get; set; }

        [DataMember(Order = 57)]
        public double QuestionLocalizationPrecision { get; set; }

        [DataMember(Order = 58)]
        public double QuestionLocalizationF1 { get; set; }

        [DataMember(Order = 59)]
        public int QuestionAnchorExpected { get; set; }

        [DataMember(Order = 60)]
        public int QuestionAnchorDetected { get; set; }

        [DataMember(Order = 61)]
        public int QuestionAnchorLabelMatches { get; set; }

        [DataMember(Order = 62)]
        public double QuestionAnchorRecall { get; set; }

        [DataMember(Order = 63)]
        public double QuestionAnchorPrecision { get; set; }

        [DataMember(Order = 64)]
        public double QuestionAnchorF1 { get; set; }

        [DataMember(Order = 65)]
        public bool QuestionAnchorBoundsApplied { get; set; }

        [DataMember(Order = 66)]
        public bool QuestionAnchorUsedLayoutFallback { get; set; }

        [DataMember(Order = 67)]
        public bool QuestionAnchorOcrAvailable { get; set; }

        [DataMember(Order = 68)]
        public List<string> QuestionAnchorDetails { get; set; }

        [DataMember(Order = 69)]
        public List<string> TickFailureDiagnostics { get; set; }

        [DataMember(Order = 70)]
        public int ConsensusObservedComponents { get; set; }

        [DataMember(Order = 71)]
        public int ConsensusCandidatePrintedComponents { get; set; }

        [DataMember(Order = 72)]
        public int ConsensusRejectedComponents { get; set; }

        [DataMember(Order = 73)]
        public int ConsensusStableComponents { get; set; }

        [DataMember(Order = 74)]
        public int ConsensusComponentTolerancePixels { get; set; }

        [DataMember(Order = 75)]
        public double ConsensusFilledComponentThreshold { get; set; }

        [DataMember(Order = 76)]
        public double ConsensusBackgroundInkThreshold { get; set; }

        [DataMember(Order = 77)]
        public int QuestionAnchorGeometryMatches { get; set; }

        [DataMember(Order = 78)]
        public double QuestionAnchorBoundaryMae { get; set; }

        [DataMember(Order = 79)]
        public double QuestionAnchorBoundaryMaxError { get; set; }

        [DataMember(Order = 80)]
        public double QuestionAnchorBoundaryMaePixels { get; set; }

        [DataMember(Order = 81)]
        public double QuestionAnchorBoundaryMaxErrorPixels { get; set; }

        [DataMember(Order = 82)]
        public double QuestionAnchorMeanIou { get; set; }

        [DataMember(Order = 83)]
        public bool ConsensusEnabled { get; set; }

        [DataMember(Order = 84)]
        public List<QuestionMarkReport> QuestionMarks { get; set; }

        [DataMember(Order = 85)]
        public int Seed { get; set; }

        [DataMember(Order = 86)]
        public string TemplatePath { get; set; }

        [DataMember(Order = 87)]
        public string TemplateSha256 { get; set; }

        [DataMember(Order = 88)]
        public string ManifestSha256 { get; set; }

        [DataMember(Order = 89)]
        public string PagesAggregateSha256 { get; set; }

        [DataMember(Order = 90)]
        public double ClassificationVerticalPadding { get; set; }

        [DataMember(Order = 91)]
        public bool ConsensusUiConfidenceOnly { get; set; }

        [DataMember(Order = 92)]
        public int ConsensusComponentClusters { get; set; }

        [DataMember(Order = 93)]
        public int ConsensusMaximumClusterPageHits { get; set; }

        [DataMember(Order = 94)]
        public bool PerPageAnchorEnabled { get; set; }

        [DataMember(Order = 95)]
        public int AttemptedPages { get; set; }

        [DataMember(Order = 96)]
        public int ExactPages { get; set; }

        [DataMember(Order = 97)]
        public int FallbackPages { get; set; }

        [DataMember(Order = 98)]
        public int TotalLabelMatches { get; set; }

        [DataMember(Order = 99)]
        public int ExpectedLabelComparisons { get; set; }

        [DataMember(Order = 100)]
        public long PerPageAnchorMilliseconds { get; set; }

        [DataMember(Order = 101)]
        public double AverageMilliseconds { get; set; }

        [DataMember(Order = 102)]
        public List<string> PerPageAnchorDetails { get; set; }

        [DataMember(Order = 103)]
        public List<ItemDecisionReport> ItemDecisions { get; set; }

        [DataMember(Order = 104)]
        public bool PageArtworkMaskEnabled { get; set; }

        [DataMember(Order = 105)]
        public int PageArtworkPages { get; set; }

        [DataMember(Order = 106)]
        public long PageArtworkStablePixels { get; set; }

        [DataMember(Order = 107)]
        public long PageArtworkCandidateComponents { get; set; }

        [DataMember(Order = 108)]
        public long PageArtworkStableComponents { get; set; }

        [DataMember(Order = 109)]
        public long PageArtworkMilliseconds { get; set; }

        [DataMember(Order = 110)]
        public List<PageAlignmentReport> PageAlignments { get; set; }
    }

    public static int Main(string[] args)
    {
        if (args.Length < 4)
        {
            Console.Error.WriteLine(
                "Usage: HundredBatchSmoke <template.png> <pages-directory> " +
                "<manifest.tsv> <report.json> [--strict] " +
                "[--stable-fraction=0.85] [--seed=20260728] " +
                 "[--classification-padding=0.008] " +
                 "[--consensus-ui-only] [--no-consensus] " +
                 "[--per-page-anchor] [--page-artwork-mask]");
            return 2;
        }

        string templatePath = Path.GetFullPath(args[0]);
        string pagesDirectory = Path.GetFullPath(args[1]);
        string manifestPath = Path.GetFullPath(args[2]);
        string reportPath = Path.GetFullPath(args[3]);
        bool strict = args.Skip(4).Any(value =>
            String.Equals(value, "--strict", StringComparison.OrdinalIgnoreCase));
        bool consensusEnabled = !args.Skip(4).Any(value =>
            String.Equals(
                value,
                "--no-consensus",
                StringComparison.OrdinalIgnoreCase));
        bool consensusUiConfidenceOnly = args.Skip(4).Any(value =>
            String.Equals(
                value,
                "--consensus-ui-only",
                StringComparison.OrdinalIgnoreCase));
        bool perPageAnchorEnabled = args.Skip(4).Any(value =>
            String.Equals(
                value,
                "--per-page-anchor",
                StringComparison.OrdinalIgnoreCase));
        bool pageArtworkMaskEnabled = args.Skip(4).Any(value =>
            String.Equals(
                value,
                "--page-artwork-mask",
                StringComparison.OrdinalIgnoreCase));
        double stableFraction = ParseStableFraction(args.Skip(4));
        int seed = ParseSeed(args.Skip(4));
        double classificationVerticalPadding =
            ParseClassificationVerticalPadding(args.Skip(4));
        if (!File.Exists(templatePath) ||
            !Directory.Exists(pagesDirectory) ||
            !File.Exists(manifestPath))
        {
            Console.Error.WriteLine("One or more pressure-test inputs do not exist.");
            return 3;
        }

        List<ExpectedItem> expected = ReadManifest(manifestPath);
        string[] expectedPages = expected
            .Select(item => item.Page)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item, NaturalStringComparer.Instance)
            .ToArray();
        List<QuestionRegion> questions = CreateQuestionRegions(expected);
        QuestionDetectionResult questionDetection;
        QuestionAnchorDetectionResult anchorDetection =
            QuestionAnchorDetector.DetectAsync(
                    templatePath,
                    CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        int templateHeight;
        using (Bitmap detectionTemplate = LoadBitmapUnlocked(templatePath))
        {
            templateHeight = detectionTemplate.Height;
            questionDetection = QuestionDetector.DetectDetailed(
                detectionTemplate);
        }
        var anchorDetails = new List<string>();
        int anchorLabelMatches = CountQuestionAnchorMatches(
            questions,
            anchorDetection.Anchors,
            anchorDetails);
        AnchorGeometryMetrics anchorGeometry =
            CalculateQuestionAnchorGeometry(
                questions,
                anchorDetection.Anchors,
                templateHeight);
        bool applyAnchorBounds =
            anchorDetection.Anchors.Count == questions.Count &&
            anchorLabelMatches == questions.Count;
        if (applyAnchorBounds)
        {
            for (int index = 0; index < questions.Count; index++)
            {
                questions[index].Bounds =
                    anchorDetection.Anchors[index].Bounds.Clamp();
            }
        }
        var localizationDetails = new List<string>();
        int localizedQuestions = CountLocalizedQuestions(
            questions,
            questionDetection.Regions,
            localizationDetails);
        var expectedLookup = expected.ToDictionary(
            item => ItemKey(item.Page, item.Question),
            item => item,
            StringComparer.OrdinalIgnoreCase);
        string reportDirectory = Path.GetDirectoryName(reportPath);
        if (!String.IsNullOrWhiteSpace(reportDirectory))
        {
            Directory.CreateDirectory(reportDirectory);
        }

        var process = Process.GetCurrentProcess();
        TimeSpan initialProcessorTime = process.TotalProcessorTime;
        var totalStopwatch = Stopwatch.StartNew();
        string importCache = Path.Combine(
            reportDirectory ?? pagesDirectory,
            "import-cache");
        Directory.CreateDirectory(importCache);

        var importStopwatch = Stopwatch.StartNew();
        List<ImportedPage> imported = DocumentImporter.ImportAsync(
                new[] { pagesDirectory },
                importCache,
                null,
                CancellationToken.None)
            .GetAwaiter()
            .GetResult();
        importStopwatch.Stop();

        var probes = new ConcurrentBag<PageProbe>();
        var pipelineStopwatch = Stopwatch.StartNew();
        string alignedCache = Path.Combine(
            reportDirectory ?? pagesDirectory,
            "aligned-cache");
        Directory.CreateDirectory(alignedCache);

        var alignmentStopwatch = Stopwatch.StartNew();
        using (var sharedTemplate = LoadBitmapUnlocked(templatePath))
        {
            Parallel.ForEach(
                imported,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Concurrency
                },
                delegate(ImportedPage page)
                {
                    probes.Add(AlignPage(
                        page,
                        sharedTemplate,
                        alignedCache));
                });
        }
        alignmentStopwatch.Stop();

        List<PageProbe> orderedProbes = probes
            .OrderBy(item => item.StudentPage.StudentName, NaturalStringComparer.Instance)
            .ToList();
        List<PageProbe> alignedProbes = orderedProbes
            .Where(item =>
                item.CoreAlignmentSucceeded &&
                String.IsNullOrWhiteSpace(item.Error) &&
                !String.IsNullOrWhiteSpace(item.AlignedImagePath))
            .ToList();

        var consensusStopwatch = Stopwatch.StartNew();
        var consensusReport = new BatchPrintedRedMaskReport();
        RedSuppressionMask printedRedMask = null;
        if (consensusEnabled)
        {
            IEnumerable<PageProbe> consensusProbes =
                consensusUiConfidenceOnly
                    ? alignedProbes.Where(item =>
                        item.UiAlignmentSucceeded)
                    : alignedProbes;
            printedRedMask = BatchPrintedRedMask.Build(
                consensusProbes
                    .Select(item => item.AlignedImagePath)
                    .ToList(),
                ConsensusMaximumSamples,
                stableFraction,
                ConsensusDilationRadius,
                CancellationToken.None,
                out consensusReport);
        }
        consensusStopwatch.Stop();

        int perPageAnchorAttemptedPages = 0;
        int perPageAnchorExactPages = 0;
        int perPageAnchorTotalLabelMatches = 0;
        int perPageAnchorExpectedLabelComparisons = 0;
        var perPageAnchorDetails = new List<string>();
        var perPageAnchorStopwatch = Stopwatch.StartNew();
        if (perPageAnchorEnabled)
        {
            foreach (PageProbe probe in alignedProbes)
            {
                perPageAnchorAttemptedPages++;
                perPageAnchorExpectedLabelComparisons += questions.Count;
                var pageAnchorStopwatch = Stopwatch.StartNew();
                int detected = 0;
                int matched = 0;
                bool exact = false;
                string failure = null;
                try
                {
                    QuestionAnchorDetectionResult pageAnchorDetection =
                        QuestionAnchorDetector.DetectAsync(
                                probe.AlignedImagePath,
                                CancellationToken.None)
                            .GetAwaiter()
                            .GetResult();
                    detected = pageAnchorDetection.Anchors.Count;
                    matched = CountQuestionAnchorMatches(
                        questions,
                        pageAnchorDetection.Anchors,
                        null);
                    perPageAnchorTotalLabelMatches += matched;
                    exact =
                        detected == questions.Count &&
                        matched == questions.Count;
                    if (exact)
                    {
                        probe.PerPageQuestionBounds =
                            pageAnchorDetection.Anchors
                                .Select(anchor => anchor.Bounds.Clamp())
                                .ToList();
                        perPageAnchorExactPages++;
                    }
                }
                catch (Exception exception)
                {
                    failure = exception.GetType().Name + ": " +
                        exception.Message;
                }
                finally
                {
                    pageAnchorStopwatch.Stop();
                }
                perPageAnchorDetails.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "student={0};detected={1};matched={2};exact={3};ms={4}{5}",
                    probe.StudentPage.StudentName,
                    detected,
                    matched,
                    exact ? "yes" : "no",
                    pageAnchorStopwatch.ElapsedMilliseconds,
                    String.IsNullOrWhiteSpace(failure)
                        ? String.Empty
                        : ";error=" + failure));
            }
        }
        perPageAnchorStopwatch.Stop();
        int perPageAnchorFallbackPages =
            perPageAnchorAttemptedPages - perPageAnchorExactPages;

        var classificationStopwatch = Stopwatch.StartNew();
        Parallel.ForEach(
            alignedProbes,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Concurrency
            },
            delegate(PageProbe probe)
            {
                ClassifyPage(
                    probe,
                    questions,
                    expectedLookup,
                    printedRedMask,
                    classificationVerticalPadding,
                    pageArtworkMaskEnabled);
            });
        classificationStopwatch.Stop();
        pipelineStopwatch.Stop();

        var batch = new BatchProject
        {
            Name = expectedPages.Length.ToString(
                CultureInfo.InvariantCulture) +
                "-page deterministic pressure test",
            Template = new TemplateDefinition
            {
                Name = Path.GetFileNameWithoutExtension(templatePath) +
                    " pressure template",
                ReferenceImagePath = templatePath,
                Questions = questions
            }
        };
        batch.TemplateId = batch.Template.Id;
        foreach (PageProbe probe in orderedProbes)
        {
            batch.StudentPages.Add(probe.StudentPage);
        }

        var statisticsStopwatch = Stopwatch.StartNew();
        StatisticsSnapshot statistics = StatisticsService.Calculate(batch);
        statisticsStopwatch.Stop();
        totalStopwatch.Stop();

        List<ActualItem> actualItems = orderedProbes
            .SelectMany(item => item.Items)
            .ToList();
        var actualKeys = new HashSet<string>(
            actualItems.Select(item => ItemKey(
                item.Page,
                item.Question)),
            StringComparer.OrdinalIgnoreCase);
        foreach (ExpectedItem missing in expected)
        {
            string key = ItemKey(missing.Page, missing.Question);
            if (actualKeys.Contains(key))
            {
                continue;
            }
            actualItems.Add(new ActualItem
            {
                Page = missing.Page,
                Question = missing.Question,
                ExpectedMark = missing.Mark,
                ExpectedCorrect = missing.IsCorrect,
                IsResolved = false,
                ActualMark = RedMarkKind.Unknown,
                ExpectedMarkX = missing.MarkX,
                ExpectedMarkY = missing.MarkY
            });
            actualKeys.Add(key);
        }
        List<string> tickFailureDiagnostics = WriteTickFailureDiagnostics(
            actualItems,
            orderedProbes,
            questions,
            Path.Combine(
                reportDirectory ?? pagesDirectory,
                "tick-failure-crops"),
            4);
        var report = new StressReport
        {
            GeneratedUtc = DateTime.UtcNow,
            Seed = seed,
            TemplatePath = templatePath,
            TemplateSha256 = ComputeFileSha256(templatePath),
            ManifestSha256 = ComputeFileSha256(manifestPath),
            PagesAggregateSha256 =
                ComputePagesAggregateSha256(pagesDirectory),
            ClassificationVerticalPadding = classificationVerticalPadding,
            ConsensusUiConfidenceOnly = consensusUiConfidenceOnly,
            PerPageAnchorEnabled = perPageAnchorEnabled,
            AttemptedPages = perPageAnchorAttemptedPages,
            ExactPages = perPageAnchorExactPages,
            FallbackPages = perPageAnchorFallbackPages,
            TotalLabelMatches =
                perPageAnchorTotalLabelMatches,
            ExpectedLabelComparisons =
                perPageAnchorExpectedLabelComparisons,
            PerPageAnchorMilliseconds =
                perPageAnchorStopwatch.ElapsedMilliseconds,
            AverageMilliseconds =
                perPageAnchorAttemptedPages == 0
                    ? 0.0
                    : perPageAnchorStopwatch.ElapsedMilliseconds /
                        (double)perPageAnchorAttemptedPages,
            PerPageAnchorDetails = perPageAnchorDetails,
            PageArtworkMaskEnabled = pageArtworkMaskEnabled,
            PageArtworkPages =
                pageArtworkMaskEnabled ? alignedProbes.Count : 0,
            PageArtworkStablePixels = alignedProbes.Sum(
                item => (long)item.PageArtworkStablePixels),
            PageArtworkCandidateComponents = alignedProbes.Sum(
                item => (long)item.PageArtworkCandidateComponents),
            PageArtworkStableComponents = alignedProbes.Sum(
                item => (long)item.PageArtworkStableComponents),
            PageArtworkMilliseconds = alignedProbes.Sum(
                item => item.PageArtworkElapsedMs),
            PageAlignments = orderedProbes
                .Select(item => new PageAlignmentReport
                {
                    Page = item.StudentPage.StudentName,
                    CoreSucceeded = item.CoreAlignmentSucceeded,
                    UiSucceeded = item.UiAlignmentSucceeded,
                    Confidence = item.AlignmentConfidence
                })
                .ToList(),
            ItemDecisions = actualItems
                .OrderBy(
                    item => item.Page,
                    NaturalStringComparer.Instance)
                .ThenBy(
                    item => item.Question,
                    NaturalStringComparer.Instance)
                .Select(item => new ItemDecisionReport
                {
                    Page = item.Page,
                    Question = item.Question,
                    ExpectedMark = item.ExpectedMark,
                    ExpectedCorrect = item.ExpectedCorrect,
                    IsResolved = item.IsResolved,
                    ActualCorrect = item.ActualCorrect,
                    ActualMark = item.ActualMark.ToString(),
                    DecisionMismatch = IsDecisionMismatch(item)
                })
                .ToList(),
            Concurrency = Concurrency,
            ExpectedPages = expectedPages.Length,
            ImportedPages = imported.Count,
            ProcessedPages = orderedProbes.Count(item =>
                item.StudentPage.Status == PageProcessingStatus.Completed),
            CoreAlignmentSuccesses = orderedProbes.Count(item =>
                item.CoreAlignmentSucceeded),
            UiAlignmentSuccesses = orderedProbes.Count(item =>
                item.UiAlignmentSucceeded),
            PipelineFailures = orderedProbes.Count(item =>
                !String.IsNullOrWhiteSpace(item.Error)),
            ExpectedItems = expected.Count,
            DecisionMismatches = actualItems.Count(IsDecisionMismatch),
            UnresolvedItems = actualItems.Count(item => !item.IsResolved),
            ImportMilliseconds = importStopwatch.ElapsedMilliseconds,
            AlignmentAndClassificationMilliseconds =
                pipelineStopwatch.ElapsedMilliseconds,
            AlignmentMilliseconds = alignmentStopwatch.ElapsedMilliseconds,
            ConsensusMilliseconds = consensusStopwatch.ElapsedMilliseconds,
            ClassificationMilliseconds =
                classificationStopwatch.ElapsedMilliseconds,
            ConsensusMaskBuilt = printedRedMask != null,
            ConsensusEnabled = consensusEnabled,
            ConsensusStableFraction = stableFraction,
            ConsensusMaximumSamples = consensusEnabled
                ? consensusReport.MaximumSamples
                : ConsensusMaximumSamples,
            ConsensusDilationRadius = consensusEnabled
                ? consensusReport.DilationRadius
                : ConsensusDilationRadius,
            ConsensusCandidateImages = consensusReport.CandidateImageCount,
            ConsensusSelectedSamples = consensusReport.SelectedSampleCount,
            ConsensusAcceptedSamples = consensusReport.AcceptedSampleCount,
            ConsensusStablePixels = consensusReport.StablePixelCount,
            ConsensusWidth = consensusReport.Width,
            ConsensusHeight = consensusReport.Height,
            ConsensusObservedComponents =
                consensusReport.ObservedComponentCount,
            ConsensusCandidatePrintedComponents =
                consensusReport.CandidatePrintedComponentCount,
            ConsensusRejectedComponents =
                consensusReport.RejectedComponentCount,
            ConsensusStableComponents =
                consensusReport.StableComponentCount,
            ConsensusComponentClusters =
                consensusReport.ComponentClusterCount,
            ConsensusMaximumClusterPageHits =
                consensusReport.MaximumClusterPageHits,
            ConsensusComponentTolerancePixels =
                consensusReport.ComponentMatchTolerancePixels,
            ConsensusFilledComponentThreshold =
                consensusReport.FilledComponentThreshold,
            ConsensusBackgroundInkThreshold =
                consensusReport.BackgroundInkThreshold,
            QuestionLocalizationExpected = questions.Count,
            QuestionLocalizationDetected = questionDetection.Regions.Count,
            QuestionLocalizationMatched = localizedQuestions,
            QuestionLocalizationRate = questions.Count == 0
                ? 0.0
                : localizedQuestions / (double)questions.Count,
            QuestionLocalizationPrecision =
                questionDetection.Regions.Count == 0
                    ? 0.0
                    : localizedQuestions /
                        (double)questionDetection.Regions.Count,
            QuestionDetectionConfidence = questionDetection.Confidence,
            QuestionDetectionColumns = questionDetection.ColumnCount,
            QuestionLocalizationDetails = localizationDetails,
            QuestionAnchorExpected = questions.Count,
            QuestionAnchorDetected = anchorDetection.Anchors.Count,
            QuestionAnchorLabelMatches = anchorLabelMatches,
            QuestionAnchorRecall = questions.Count == 0
                ? 0.0
                : anchorLabelMatches / (double)questions.Count,
            QuestionAnchorPrecision = anchorDetection.Anchors.Count == 0
                ? 0.0
                : anchorLabelMatches /
                    (double)anchorDetection.Anchors.Count,
            QuestionAnchorBoundsApplied = applyAnchorBounds,
            QuestionAnchorUsedLayoutFallback =
                anchorDetection.UsedLayoutFallback,
            QuestionAnchorOcrAvailable = anchorDetection.OcrAvailable,
            QuestionAnchorDetails = anchorDetails,
            QuestionAnchorGeometryMatches = anchorGeometry.Matched,
            QuestionAnchorBoundaryMae =
                anchorGeometry.BoundaryMeanAbsoluteError,
            QuestionAnchorBoundaryMaxError =
                anchorGeometry.BoundaryMaximumAbsoluteError,
            QuestionAnchorBoundaryMaePixels =
                anchorGeometry.BoundaryMeanAbsolutePixels,
            QuestionAnchorBoundaryMaxErrorPixels =
                anchorGeometry.BoundaryMaximumAbsolutePixels,
            QuestionAnchorMeanIou =
                anchorGeometry.MeanIntersectionOverUnion,
            TickFailureDiagnostics = tickFailureDiagnostics,
            StatisticsMilliseconds = statisticsStopwatch.ElapsedMilliseconds,
            TotalMilliseconds = totalStopwatch.ElapsedMilliseconds,
            StatisticsAnomalies = statistics.Anomalies.Count
        };
        report.QuestionLocalizationF1 =
            report.QuestionLocalizationRate +
            report.QuestionLocalizationPrecision <= 0.0
                ? 0.0
                : 2.0 *
                  report.QuestionLocalizationRate *
                  report.QuestionLocalizationPrecision /
                  (report.QuestionLocalizationRate +
                   report.QuestionLocalizationPrecision);
        report.QuestionAnchorF1 =
            report.QuestionAnchorRecall +
            report.QuestionAnchorPrecision <= 0.0
                ? 0.0
                : 2.0 *
                  report.QuestionAnchorRecall *
                  report.QuestionAnchorPrecision /
                  (report.QuestionAnchorRecall +
                   report.QuestionAnchorPrecision);

        long[] pageTimes = orderedProbes
            .Select(item => item.ElapsedMilliseconds)
            .OrderBy(value => value)
            .ToArray();
        report.AveragePageMilliseconds = pageTimes.Length == 0
            ? 0.0
            : pageTimes.Average();
        report.P95PageMilliseconds = pageTimes.Length == 0
            ? 0
            : pageTimes[Math.Min(
                pageTimes.Length - 1,
                (int)Math.Ceiling(pageTimes.Length * 0.95) - 1)];
        report.PagesPerSecond = report.TotalMilliseconds <= 0
            ? 0.0
            : report.ProcessedPages * 1000.0 / report.TotalMilliseconds;

        process.Refresh();
        report.PeakWorkingSetMegabytes =
            process.PeakWorkingSet64 / (1024.0 * 1024.0);
        report.ProcessorTimeSeconds =
            (process.TotalProcessorTime - initialProcessorTime).TotalSeconds;
        foreach (PageProbe probe in orderedProbes)
        {
            if (!String.IsNullOrWhiteSpace(probe.Error))
            {
                report.Errors.Add(
                    probe.StudentPage.StudentName + ": " + probe.Error);
            }
        }

        foreach (QuestionRegion question in questions)
        {
            List<ExpectedItem> expectedForQuestion = expected
                .Where(item => String.Equals(
                    item.Question,
                    question.Number,
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
            List<ActualItem> actualForQuestion = actualItems
                .Where(item => String.Equals(
                    item.Question,
                    question.Number,
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
            QuestionSummary summary = statistics.QuestionSummaries.First(item =>
                String.Equals(
                    item.QuestionId,
                    question.Id,
                    StringComparison.OrdinalIgnoreCase));
            var questionReport = new QuestionReport
            {
                Question = question.Number,
                ExpectedCorrect = expectedForQuestion.Count(item => item.IsCorrect),
                ExpectedIncorrect = expectedForQuestion.Count(item => !item.IsCorrect),
                ActualCorrect = summary.CorrectCount,
                ActualIncorrect = summary.IncorrectCount,
                Unresolved = summary.UnresolvedCount,
                DecisionMismatches = actualForQuestion.Count(IsDecisionMismatch)
            };
            List<ActualItem> noMarkForQuestion = actualForQuestion
                .Where(item => String.Equals(
                    item.ExpectedMark,
                    "None",
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
            questionReport.NoMarkCases = noMarkForQuestion.Count;
            questionReport.NoMarkFalsePositives = noMarkForQuestion.Count(item =>
                !item.IsResolved || !item.ActualCorrect);
            questionReport.NoMarkFalsePositiveRate =
                questionReport.NoMarkCases == 0
                    ? 0.0
                    : questionReport.NoMarkFalsePositives /
                        (double)questionReport.NoMarkCases;
            List<ActualItem> ticksForQuestion = actualForQuestion
                .Where(item => String.Equals(
                    item.ExpectedMark,
                    "Tick",
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
            questionReport.TickCases = ticksForQuestion.Count;
            questionReport.TickCorrectDecisions = ticksForQuestion.Count(item =>
                item.IsResolved && item.ActualCorrect);
            questionReport.TickDetectedAsTick = ticksForQuestion.Count(item =>
                item.ActualMark == RedMarkKind.Tick);
            questionReport.TickMismatches = ticksForQuestion.Count(
                IsDecisionMismatch);
            questionReport.StatisticsMatch =
                questionReport.ExpectedCorrect == questionReport.ActualCorrect &&
                questionReport.ExpectedIncorrect == questionReport.ActualIncorrect &&
                questionReport.Unresolved == 0;
            int itemCorrect = actualForQuestion.Count(item =>
                item.IsResolved && item.ActualCorrect);
            int itemIncorrect = actualForQuestion.Count(item =>
                item.IsResolved && !item.ActualCorrect);
            int itemUnresolved = actualForQuestion.Count(item =>
                !item.IsResolved);
            questionReport.InternalStatisticsMatch =
                questionReport.ActualCorrect == itemCorrect &&
                questionReport.ActualIncorrect == itemIncorrect &&
                questionReport.Unresolved == itemUnresolved;
            report.Questions.Add(questionReport);
        }
        report.StatisticsMismatchQuestions = report.Questions.Count(item =>
            !item.StatisticsMatch);
        report.InternalStatisticsMismatchQuestions = report.Questions.Count(item =>
            !item.InternalStatisticsMatch);

        double[] alignmentConfidences = orderedProbes
            .Where(item => String.IsNullOrWhiteSpace(item.Error))
            .Select(item => item.AlignmentConfidence)
            .ToArray();
        report.MinimumAlignmentConfidence = alignmentConfidences.Length == 0
            ? 0.0
            : alignmentConfidences.Min();
        report.AverageAlignmentConfidence = alignmentConfidences.Length == 0
            ? 0.0
            : alignmentConfidences.Average();
        report.MaximumAlignmentConfidence = alignmentConfidences.Length == 0
            ? 0.0
            : alignmentConfidences.Max();

        foreach (IGrouping<string, ActualItem> group in actualItems
            .GroupBy(item => item.ExpectedMark, StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
        {
            List<ActualItem> items = group.ToList();
            report.Marks.Add(new MarkReport
            {
                ExpectedMark = group.Key,
                Cases = items.Count,
                ExpectedCorrect = items.Count(item => item.ExpectedCorrect),
                ActualCorrect = items.Count(item =>
                    item.IsResolved && item.ActualCorrect),
                ActualIncorrect = items.Count(item =>
                    item.IsResolved && !item.ActualCorrect),
                Unresolved = items.Count(item => !item.IsResolved),
                DecisionMismatches = items.Count(IsDecisionMismatch),
                ActualMarks = items
                    .GroupBy(item => item.ActualMark)
                    .OrderByDescending(item => item.Count())
                    .Select(item => item.Key + "=" + item.Count())
                    .ToList()
            });
        }

        string[] expectedMarkOrder =
        {
            "None",
            "Tick",
            "Cross",
            "PartialTick",
            "Circle",
            "QuestionMark"
        };
        foreach (QuestionRegion question in questions)
        {
            foreach (string expectedMark in expectedMarkOrder)
            {
                List<ActualItem> cells = actualItems.Where(item =>
                    String.Equals(
                        item.Question,
                        question.Number,
                        StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(
                        item.ExpectedMark,
                        expectedMark,
                        StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (cells.Count == 0)
                {
                    continue;
                }
                int mismatches = cells.Count(IsDecisionMismatch);
                report.QuestionMarks.Add(new QuestionMarkReport
                {
                    Question = question.Number,
                    ExpectedMark = expectedMark,
                    Cases = cells.Count,
                    ExpectedCorrect = cells.Count(item =>
                        item.ExpectedCorrect),
                    ActualCorrect = cells.Count(item =>
                        item.IsResolved && item.ActualCorrect),
                    ActualIncorrect = cells.Count(item =>
                        item.IsResolved && !item.ActualCorrect),
                    Unresolved = cells.Count(item => !item.IsResolved),
                    DecisionMatches = cells.Count - mismatches,
                    DecisionMismatches = mismatches,
                    ActualMarks = cells
                        .GroupBy(item => item.ActualMark)
                        .OrderByDescending(item => item.Count())
                        .Select(item => item.Key + "=" + item.Count())
                        .ToList()
                });
            }
        }

        List<ActualItem> q10NoMark = actualItems.Where(item =>
            String.Equals(item.Question, "10", StringComparison.OrdinalIgnoreCase) &&
            String.Equals(item.ExpectedMark, "None", StringComparison.OrdinalIgnoreCase))
            .ToList();
        report.Q10NoMarkCases = q10NoMark.Count;
        report.Q10NoMarkFalsePositives = q10NoMark.Count(item =>
            item.IsResolved && !item.ActualCorrect);
        report.Q10NoMarkUnresolved = q10NoMark.Count(item => !item.IsResolved);
        report.Q10NoMarkFalsePositiveRate = report.Q10NoMarkCases == 0
            ? 0.0
            : (report.Q10NoMarkFalsePositives + report.Q10NoMarkUnresolved) /
                (double)report.Q10NoMarkCases;
        report.Q10NoneActualMarks = q10NoMark
            .GroupBy(item => item.ActualMark)
            .OrderByDescending(group => group.Count())
            .Select(group => group.Key + "=" + group.Count())
            .ToList();

        report.StructuralTargetPassed =
            report.ImportedPages == report.ExpectedPages &&
            report.ProcessedPages == report.ExpectedPages &&
            report.CoreAlignmentSuccesses == report.ExpectedPages &&
            report.PipelineFailures == 0;
        report.StrictTargetPassed =
            report.StructuralTargetPassed &&
            report.UiAlignmentSuccesses == report.ExpectedPages &&
            report.QuestionAnchorLabelMatches ==
                report.QuestionAnchorExpected &&
            report.QuestionAnchorBoundsApplied &&
            report.DecisionMismatches == 0 &&
            report.UnresolvedItems == 0 &&
            report.StatisticsMismatchQuestions == 0 &&
            report.InternalStatisticsMismatchQuestions == 0;

        WriteReport(reportPath, report);
        PrintReport(report, reportPath, strict);

        if (!report.StructuralTargetPassed)
        {
            return 5;
        }
        if (strict && !report.StrictTargetPassed)
        {
            return 6;
        }
        return 0;
    }

    private static PageProbe AlignPage(
        ImportedPage imported,
        Bitmap sharedTemplate,
        string alignedDirectory)
    {
        var probe = new PageProbe
        {
            StudentPage = new StudentPage
            {
                Id = imported.Id,
                StudentName = imported.StudentName,
                SourcePath = imported.SourcePath,
                ImagePath = imported.ImagePath,
                SourcePageNumber = imported.SourcePageNumber,
                Status = PageProcessingStatus.Processing
            }
        };
        var stopwatch = Stopwatch.StartNew();
        try
        {
            Bitmap template;
            lock (sharedTemplate)
            {
                template = new Bitmap(sharedTemplate);
            }
            using (var source = LoadBitmapUnlocked(imported.ImagePath))
            using (template)
            using (var aligned = PageAligner.Align(source, template))
            {
                probe.CoreAlignmentSucceeded =
                    aligned.IsSuccessful &&
                    aligned.Image != null;
                if (!probe.CoreAlignmentSucceeded)
                {
                    throw new InvalidOperationException(
                        String.IsNullOrWhiteSpace(aligned.Message)
                            ? "PageAligner did not produce a usable aligned page."
                            : aligned.Message);
                }
                probe.UiAlignmentSucceeded =
                    probe.CoreAlignmentSucceeded &&
                    aligned.Confidence >= UiAlignmentThreshold;
                probe.AlignmentConfidence = aligned.Confidence;
                probe.Rotation = aligned.OrientationDegrees;
                string alignedPath = Path.Combine(
                    alignedDirectory,
                    probe.StudentPage.Id + ".jpg");
                SaveJpeg(aligned.Image, alignedPath, 88L);
                probe.AlignedImagePath = alignedPath;
                probe.StudentPage.Alignment = new AlignmentResult
                {
                    IsSuccessful = probe.UiAlignmentSucceeded,
                    Confidence = aligned.Confidence,
                    RotationDegrees = aligned.OrientationDegrees,
                    CacheKey = alignedPath,
                    Warning = probe.UiAlignmentSucceeded
                        ? null
                        : aligned.Message
                };
                if (!probe.UiAlignmentSucceeded)
                {
                    probe.StudentPage.Anomalies.Add(new AnomalyRecord
                    {
                        Kind = AnomalyKind.AlignmentFailed,
                        StudentPageId = probe.StudentPage.Id,
                        StudentName = probe.StudentPage.StudentName,
                        Message = String.IsNullOrWhiteSpace(aligned.Message)
                            ? "Alignment confidence is below the UI threshold."
                            : aligned.Message,
                        Confidence = aligned.Confidence,
                        RequiresReview = true
                    });
                }
            }
        }
        catch (Exception exception)
        {
            probe.Error = exception.ToString();
            probe.StudentPage.Status = PageProcessingStatus.Failed;
            probe.StudentPage.FailureMessage = exception.Message;
            probe.StudentPage.Anomalies.Add(new AnomalyRecord
            {
                Kind = AnomalyKind.ProcessingFailed,
                StudentPageId = probe.StudentPage.Id,
                StudentName = probe.StudentPage.StudentName,
                Message = exception.Message,
                RequiresReview = true
            });
        }
        finally
        {
            stopwatch.Stop();
            probe.AlignmentMilliseconds = stopwatch.ElapsedMilliseconds;
            probe.ElapsedMilliseconds += stopwatch.ElapsedMilliseconds;
        }
        return probe;
    }

    private static void ClassifyPage(
        PageProbe probe,
        IList<QuestionRegion> questions,
        IDictionary<string, ExpectedItem> expectedLookup,
        RedSuppressionMask printedRedMask,
        double classificationVerticalPadding,
        bool pageArtworkMaskEnabled)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            if (!probe.CoreAlignmentSucceeded ||
                String.IsNullOrWhiteSpace(probe.AlignedImagePath))
            {
                throw new InvalidOperationException(
                    "The page does not have a usable aligned cache image.");
            }

            using (var alignedImage = LoadBitmapUnlocked(
                probe.AlignedImagePath))
            {
                RedSuppressionMask classificationMask = printedRedMask;
                if (pageArtworkMaskEnabled)
                {
                    var pageArtworkStopwatch = Stopwatch.StartNew();
                    try
                    {
                        BatchPrintedRedMaskReport pageArtworkReport;
                        classificationMask =
                            BatchPrintedRedMask.BuildPageArtworkMask(
                                alignedImage,
                                printedRedMask,
                                ConsensusDilationRadius,
                                out pageArtworkReport);
                        probe.PageArtworkStablePixels =
                            pageArtworkReport.StablePixelCount;
                        probe.PageArtworkCandidateComponents =
                            pageArtworkReport.CandidatePrintedComponentCount;
                        probe.PageArtworkStableComponents =
                            pageArtworkReport.StableComponentCount;
                    }
                    finally
                    {
                        pageArtworkStopwatch.Stop();
                        probe.PageArtworkElapsedMs =
                            pageArtworkStopwatch.ElapsedMilliseconds;
                    }
                }

                for (int questionIndex = 0;
                    questionIndex < questions.Count;
                    questionIndex++)
                {
                    QuestionRegion question = questions[questionIndex];
                    NormalizedRectangle rawBounds =
                        probe.PerPageQuestionBounds != null &&
                        probe.PerPageQuestionBounds.Count == questions.Count
                            ? probe.PerPageQuestionBounds[questionIndex]
                            : question.Bounds;
                    NormalizedRectangle classificationBounds =
                        new NormalizedRectangle(
                            rawBounds.X,
                            rawBounds.Y - classificationVerticalPadding,
                            rawBounds.Width,
                            rawBounds.Height +
                                2.0 * classificationVerticalPadding)
                        .Clamp();
                    ClassificationResult classification =
                        classificationMask == null
                            ? MarkClassifier.Classify(
                                alignedImage,
                                classificationBounds)
                            : MarkClassifier.Classify(
                                alignedImage,
                                classificationBounds,
                                classificationMask,
                                ConsensusDilationRadius);
                    QuestionResult result = classification.ToQuestionResult(
                        question.Id,
                        question.Number);
                    probe.StudentPage.QuestionResults.Add(result);
                    ExpectedItem expected;
                    string key = ItemKey(
                        probe.StudentPage.StudentName,
                        question.Number);
                    if (!expectedLookup.TryGetValue(key, out expected))
                    {
                        throw new InvalidDataException(
                            "Manifest entry missing for " + key);
                    }
                    probe.Items.Add(new ActualItem
                    {
                        Page = probe.StudentPage.StudentName,
                        Question = question.Number,
                        ExpectedMark = expected.Mark,
                        ExpectedCorrect = expected.IsCorrect,
                        IsResolved = result.IsResolved,
                        ActualCorrect = result.IsCorrect,
                        ActualMark = result.MarkKind,
                        Confidence = result.Confidence,
                        RedPixelCount = classification.RedPixelCount,
                        RedBounds = classification.RedBounds,
                        ExpectedMarkX = expected.MarkX,
                        ExpectedMarkY = expected.MarkY
                    });
                    if (classification.IsAnomaly)
                    {
                        probe.StudentPage.Anomalies.Add(new AnomalyRecord
                        {
                            Kind = AnomalyKind.UncertainRecognition,
                            StudentPageId = probe.StudentPage.Id,
                            StudentName = probe.StudentPage.StudentName,
                            QuestionId = question.Id,
                            QuestionNumber = question.Number,
                            Message = classification.Reason,
                            Confidence = classification.Confidence,
                            RequiresReview = true
                        });
                    }
                }
            }
            probe.StudentPage.Status = PageProcessingStatus.Completed;
        }
        catch (Exception exception)
        {
            probe.Error = exception.ToString();
            probe.StudentPage.Status = PageProcessingStatus.Failed;
            probe.StudentPage.FailureMessage = exception.Message;
            probe.StudentPage.Anomalies.Add(new AnomalyRecord
            {
                Kind = AnomalyKind.ProcessingFailed,
                StudentPageId = probe.StudentPage.Id,
                StudentName = probe.StudentPage.StudentName,
                Message = exception.Message,
                RequiresReview = true
            });
        }
        finally
        {
            stopwatch.Stop();
            probe.ClassificationMilliseconds = stopwatch.ElapsedMilliseconds;
            probe.ElapsedMilliseconds += stopwatch.ElapsedMilliseconds;
        }
    }

    private static List<ExpectedItem> ReadManifest(string path)
    {
        var result = new List<ExpectedItem>();
        string[] lines = File.ReadAllLines(path, Encoding.UTF8);
        for (int index = 1; index < lines.Length; index++)
        {
            if (String.IsNullOrWhiteSpace(lines[index]))
            {
                continue;
            }
            string[] columns = lines[index].Split('\t');
            if (columns.Length != 8 && columns.Length != 10)
            {
                throw new InvalidDataException(
                    "Invalid manifest row " + (index + 1));
            }
            result.Add(new ExpectedItem
            {
                Page = columns[0],
                Question = columns[1],
                Mark = columns[2],
                IsCorrect = columns[3] == "1",
                Bounds = new NormalizedRectangle(
                    Double.Parse(columns[4], CultureInfo.InvariantCulture),
                    Double.Parse(columns[5], CultureInfo.InvariantCulture),
                    Double.Parse(columns[6], CultureInfo.InvariantCulture),
                    Double.Parse(columns[7], CultureInfo.InvariantCulture)),
                MarkX = columns.Length >= 10
                    ? Double.Parse(
                        columns[8],
                        CultureInfo.InvariantCulture)
                    : Double.NaN,
                MarkY = columns.Length >= 10
                    ? Double.Parse(
                        columns[9],
                        CultureInfo.InvariantCulture)
                    : Double.NaN
            });
        }
        if (result.Count == 0)
        {
            throw new InvalidDataException("Manifest contains no expected items.");
        }
        return result;
    }

    private static double ParseStableFraction(IEnumerable<string> arguments)
    {
        double result = DefaultConsensusStableFraction;
        const string Prefix = "--stable-fraction=";
        foreach (string argument in arguments)
        {
            if (argument == null ||
                !argument.StartsWith(
                    Prefix,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            double parsed;
            if (!Double.TryParse(
                    argument.Substring(Prefix.Length),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out parsed) ||
                parsed <= 0.0 ||
                parsed > 1.0)
            {
                throw new ArgumentException(
                    "Consensus stable fraction must be in (0, 1].");
            }
            result = parsed;
        }
        return result;
    }

    private static int ParseSeed(IEnumerable<string> arguments)
    {
        const string Prefix = "--seed=";
        foreach (string argument in arguments)
        {
            if (argument == null ||
                !argument.StartsWith(
                    Prefix,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            int parsed;
            if (!Int32.TryParse(
                    argument.Substring(Prefix.Length),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out parsed))
            {
                throw new ArgumentException("Seed must be a 32-bit integer.");
            }
            return parsed;
        }
        return 0;
    }

    private static double ParseClassificationVerticalPadding(
        IEnumerable<string> arguments)
    {
        const string Prefix = "--classification-padding=";
        foreach (string argument in arguments)
        {
            if (argument == null ||
                !argument.StartsWith(
                    Prefix,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            double parsed;
            if (!Double.TryParse(
                    argument.Substring(Prefix.Length),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out parsed) ||
                parsed < 0.0 ||
                parsed > 0.5)
            {
                throw new ArgumentException(
                    "Classification vertical padding must be in [0, 0.5].");
            }
            return parsed;
        }
        return 0.0;
    }

    private static string ComputePagesAggregateSha256(string directory)
    {
        var rows = new List<string>();
        foreach (string path in Directory.GetFiles(directory, "*.jpg")
            .OrderBy(
                item => Path.GetFileName(item),
                NaturalStringComparer.Instance))
        {
            rows.Add(
                Path.GetFileName(path) + " " +
                ComputeFileSha256(path));
        }
        byte[] bytes = Encoding.UTF8.GetBytes(
            String.Join("\n", rows.ToArray()));
        using (SHA256 hash = SHA256.Create())
        {
            return ToHex(hash.ComputeHash(bytes));
        }
    }

    private static string ComputeFileSha256(string path)
    {
        using (var input = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete))
        using (SHA256 hash = SHA256.Create())
        {
            return ToHex(hash.ComputeHash(input));
        }
    }

    private static string ToHex(byte[] bytes)
    {
        var result = new StringBuilder(bytes.Length * 2);
        foreach (byte value in bytes)
        {
            result.Append(value.ToString("X2", CultureInfo.InvariantCulture));
        }
        return result.ToString();
    }

    private static List<QuestionRegion> CreateQuestionRegions(
        IEnumerable<ExpectedItem> expected)
    {
        var result = new List<QuestionRegion>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ExpectedItem item in expected)
        {
            if (!seen.Add(item.Question))
            {
                continue;
            }
            result.Add(new QuestionRegion
            {
                Id = "pressure-q-" + result.Count,
                Number = item.Question,
                DisplayName = item.Question,
                SortOrder = result.Count,
                Bounds = item.Bounds.Clamp(),
                Enabled = true
            });
        }
        return result;
    }

    private static int CountLocalizedQuestions(
        IList<QuestionRegion> expectedQuestions,
        IList<NormalizedRectangle> detectedRegions,
        IList<string> details)
    {
        int expectedCount = expectedQuestions == null
            ? 0
            : expectedQuestions.Count;
        int detectedCount = detectedRegions == null
            ? 0
            : detectedRegions.Count;
        var pairs = new List<Tuple<double, int, int>>();
        var bestIou = new double[expectedCount];
        for (int expectedIndex = 0;
            expectedIndex < expectedCount;
            expectedIndex++)
        {
            for (int detectedIndex = 0;
                detectedIndex < detectedCount;
                detectedIndex++)
            {
                double iou = IntersectionOverUnion(
                    expectedQuestions[expectedIndex].Bounds,
                    detectedRegions[detectedIndex]);
                bestIou[expectedIndex] = Math.Max(
                    bestIou[expectedIndex],
                    iou);
                pairs.Add(Tuple.Create(
                    iou,
                    expectedIndex,
                    detectedIndex));
            }
        }
        pairs.Sort(delegate(
            Tuple<double, int, int> first,
            Tuple<double, int, int> second)
        {
            return second.Item1.CompareTo(first.Item1);
        });

        var expectedMatched = new bool[expectedCount];
        var detectedMatched = new bool[detectedCount];
        int matches = 0;
        foreach (Tuple<double, int, int> pair in pairs)
        {
            if (pair.Item1 < QuestionLocalizationIouThreshold)
            {
                break;
            }
            if (expectedMatched[pair.Item2] ||
                detectedMatched[pair.Item3])
            {
                continue;
            }
            expectedMatched[pair.Item2] = true;
            detectedMatched[pair.Item3] = true;
            matches++;
        }
        if (details != null)
        {
            for (int index = 0; index < expectedCount; index++)
            {
                details.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "question={0};matched={1};best-iou={2:0.000}",
                    expectedQuestions[index].Number,
                    expectedMatched[index] ? "yes" : "no",
                    bestIou[index]));
            }
        }
        return matches;
    }

    private static int CountQuestionAnchorMatches(
        IList<QuestionRegion> expectedQuestions,
        IList<QuestionAnchor> anchors,
        IList<string> details)
    {
        int expectedCount = expectedQuestions == null
            ? 0
            : expectedQuestions.Count;
        int detectedCount = anchors == null ? 0 : anchors.Count;
        int commonCount = Math.Min(expectedCount, detectedCount);
        int matches = 0;
        for (int index = 0; index < commonCount; index++)
        {
            string expected = NormalizeQuestionLabel(
                expectedQuestions[index].Number);
            string actual = NormalizeQuestionLabel(
                anchors[index].Label);
            bool matched = String.Equals(
                expected,
                actual,
                StringComparison.OrdinalIgnoreCase);
            if (matched)
            {
                matches++;
            }
            if (details != null)
            {
                details.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "index={0};expected={1};actual={2};matched={3};" +
                    "level={4};source={5};confidence={6:0.000};" +
                    "bounds={7:0.000},{8:0.000},{9:0.000},{10:0.000}",
                    index,
                    expectedQuestions[index].Number,
                    anchors[index].Label,
                    matched ? "yes" : "no",
                    anchors[index].Level,
                    anchors[index].Source,
                    anchors[index].Confidence,
                    anchors[index].Bounds.X,
                    anchors[index].Bounds.Y,
                    anchors[index].Bounds.Width,
                    anchors[index].Bounds.Height));
            }
        }
        if (details != null)
        {
            for (int index = commonCount; index < expectedCount; index++)
            {
                details.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "index={0};expected={1};actual=<missing>;matched=no",
                    index,
                    expectedQuestions[index].Number));
            }
            for (int index = commonCount; index < detectedCount; index++)
            {
                details.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "index={0};expected=<none>;actual={1};matched=no;" +
                    "level={2};source={3};confidence={4:0.000}",
                    index,
                    anchors[index].Label,
                    anchors[index].Level,
                    anchors[index].Source,
                    anchors[index].Confidence));
            }
        }
        return matches;
    }

    private static AnchorGeometryMetrics CalculateQuestionAnchorGeometry(
        IList<QuestionRegion> expectedQuestions,
        IList<QuestionAnchor> anchors,
        int templateHeight)
    {
        var result = new AnchorGeometryMetrics();
        int common = Math.Min(
            expectedQuestions == null ? 0 : expectedQuestions.Count,
            anchors == null ? 0 : anchors.Count);
        double boundaryErrorSum = 0.0;
        double iouSum = 0.0;
        for (int index = 0; index < common; index++)
        {
            if (!String.Equals(
                    NormalizeQuestionLabel(
                        expectedQuestions[index].Number),
                    NormalizeQuestionLabel(anchors[index].Label),
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            NormalizedRectangle expected =
                expectedQuestions[index].Bounds;
            NormalizedRectangle actual = anchors[index].Bounds;
            double topError = Math.Abs(expected.Y - actual.Y);
            double bottomError = Math.Abs(
                expected.Bottom - actual.Bottom);
            boundaryErrorSum += topError + bottomError;
            result.BoundaryMaximumAbsoluteError = Math.Max(
                result.BoundaryMaximumAbsoluteError,
                Math.Max(topError, bottomError));
            iouSum += IntersectionOverUnion(expected, actual);
            result.Matched++;
        }
        if (result.Matched > 0)
        {
            result.BoundaryMeanAbsoluteError =
                boundaryErrorSum / (result.Matched * 2.0);
            result.MeanIntersectionOverUnion =
                iouSum / result.Matched;
        }
        result.BoundaryMeanAbsolutePixels =
            result.BoundaryMeanAbsoluteError * templateHeight;
        result.BoundaryMaximumAbsolutePixels =
            result.BoundaryMaximumAbsoluteError * templateHeight;
        return result;
    }

    private static string NormalizeQuestionLabel(string value)
    {
        return (value ?? String.Empty)
            .Trim()
            .Replace("（", "(")
            .Replace("）", ")")
            .Replace(" ", String.Empty);
    }

    private static double IntersectionOverUnion(
        NormalizedRectangle first,
        NormalizedRectangle second)
    {
        double left = Math.Max(first.X, second.X);
        double top = Math.Max(first.Y, second.Y);
        double right = Math.Min(first.Right, second.Right);
        double bottom = Math.Min(first.Bottom, second.Bottom);
        double intersection = Math.Max(0.0, right - left) *
                              Math.Max(0.0, bottom - top);
        double firstArea = Math.Max(0.0, first.Width) *
                           Math.Max(0.0, first.Height);
        double secondArea = Math.Max(0.0, second.Width) *
                            Math.Max(0.0, second.Height);
        double union = firstArea + secondArea - intersection;
        return union <= 0.0 ? 0.0 : intersection / union;
    }

    private static bool IsDecisionMismatch(ActualItem item)
    {
        return !item.IsResolved || item.ActualCorrect != item.ExpectedCorrect;
    }

    private static string ItemKey(string page, string question)
    {
        return page + "\u001f" + question;
    }

    private static List<string> WriteTickFailureDiagnostics(
        IEnumerable<ActualItem> actualItems,
        IList<PageProbe> probes,
        IList<QuestionRegion> questions,
        string outputDirectory,
        int maximum)
    {
        var result = new List<string>();
        List<ActualItem> ticks = actualItems
            .Where(item =>
                String.Equals(
                    item.ExpectedMark,
                    "Tick",
                    StringComparison.OrdinalIgnoreCase) &&
                item.IsResolved &&
                probes.Any(probe =>
                    String.Equals(
                        probe.StudentPage.StudentName,
                        item.Page,
                        StringComparison.OrdinalIgnoreCase) &&
                    !String.IsNullOrWhiteSpace(
                        probe.AlignedImagePath)))
            .OrderBy(item => item.Page, NaturalStringComparer.Instance)
            .ThenBy(item => item.Question, NaturalStringComparer.Instance)
            .ToList();
        var selected = new List<ActualItem>();
        AddFirstTickDiagnostic(
            selected,
            ticks,
            item => IsDecisionMismatch(item));
        AddFirstTickDiagnostic(
            selected,
            ticks,
            item =>
                !IsDecisionMismatch(item) &&
                item.ActualMark != RedMarkKind.Tick);
        AddFirstTickDiagnostic(
            selected,
            ticks,
            item => item.ActualMark == RedMarkKind.Tick);
        foreach (ActualItem item in ticks)
        {
            if (selected.Count >= maximum)
            {
                break;
            }
            if (!selected.Contains(item))
            {
                selected.Add(item);
            }
        }
        if (selected.Count == 0)
        {
            return result;
        }
        Directory.CreateDirectory(outputDirectory);
        foreach (ActualItem failure in selected.Take(
            Math.Max(0, maximum)))
        {
            PageProbe probe = probes.First(item => String.Equals(
                item.StudentPage.StudentName,
                failure.Page,
                StringComparison.OrdinalIgnoreCase));
            QuestionRegion question = questions.First(item => String.Equals(
                item.Number,
                failure.Question,
                StringComparison.OrdinalIgnoreCase));
            string safeQuestion = failure.Question
                .Replace("(", "_")
                .Replace(")", String.Empty)
                .Replace("（", "_")
                .Replace("）", String.Empty);
            string cropPath = Path.Combine(
                outputDirectory,
                failure.Page + "-q" + safeQuestion + ".jpg");
            double expectedCropX = Double.NaN;
            double expectedCropY = Double.NaN;
            using (Bitmap aligned = LoadBitmapUnlocked(
                probe.AlignedImagePath))
            using (Bitmap crop = CropNormalized(
                aligned,
                question.Bounds))
            {
                if (!Double.IsNaN(failure.ExpectedMarkX) &&
                    !Double.IsNaN(failure.ExpectedMarkY))
                {
                    expectedCropX =
                        (failure.ExpectedMarkX - question.Bounds.X) /
                        Math.Max(0.000001, question.Bounds.Width) *
                        crop.Width;
                    expectedCropY =
                        (failure.ExpectedMarkY - question.Bounds.Y) /
                        Math.Max(0.000001, question.Bounds.Height) *
                        crop.Height;
                }
                SaveJpeg(crop, cropPath, 90L);
            }
            failure.DiagnosticCropPath = cropPath;
            result.Add(String.Format(
                CultureInfo.InvariantCulture,
                "page={0};question={1};actual={2};red-pixels={3};" +
                "red-bounds={4},{5},{6},{7};expected-anchor={8:0.0},{9:0.0};" +
                "decision-match={10};shape-match={11};confidence={12:0.000};" +
                "crop={13}",
                failure.Page,
                failure.Question,
                failure.ActualMark,
                failure.RedPixelCount,
                failure.RedBounds.X,
                failure.RedBounds.Y,
                failure.RedBounds.Width,
                failure.RedBounds.Height,
                expectedCropX,
                expectedCropY,
                IsDecisionMismatch(failure) ? "no" : "yes",
                failure.ActualMark == RedMarkKind.Tick ? "yes" : "no",
                failure.Confidence,
                cropPath));
        }
        return result;
    }

    private static void AddFirstTickDiagnostic(
        IList<ActualItem> selected,
        IEnumerable<ActualItem> candidates,
        Func<ActualItem, bool> predicate)
    {
        ActualItem match = candidates.FirstOrDefault(item =>
            predicate(item) && !selected.Contains(item));
        if (match != null)
        {
            selected.Add(match);
        }
    }

    private static Bitmap CropNormalized(
        Bitmap source,
        NormalizedRectangle bounds)
    {
        NormalizedRectangle clamped = bounds.Clamp();
        int left = Math.Max(
            0,
            Math.Min(
                source.Width - 1,
                (int)Math.Floor(clamped.X * source.Width)));
        int top = Math.Max(
            0,
            Math.Min(
                source.Height - 1,
                (int)Math.Floor(clamped.Y * source.Height)));
        int right = Math.Max(
            left + 1,
            Math.Min(
                source.Width,
                (int)Math.Ceiling(clamped.Right * source.Width)));
        int bottom = Math.Max(
            top + 1,
            Math.Min(
                source.Height,
                (int)Math.Ceiling(clamped.Bottom * source.Height)));
        return source.Clone(
            Rectangle.FromLTRB(left, top, right, bottom),
            PixelFormat.Format24bppRgb);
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

    private static void SaveJpeg(Bitmap bitmap, string path, long quality)
    {
        string directory = Path.GetDirectoryName(path);
        if (!String.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }
        ImageCodecInfo encoder = ImageCodecInfo.GetImageEncoders()
            .FirstOrDefault(item => item.FormatID == ImageFormat.Jpeg.Guid);
        if (encoder == null)
        {
            bitmap.Save(path, ImageFormat.Jpeg);
            return;
        }
        using (var parameters = new EncoderParameters(1))
        {
            parameters.Param[0] = new EncoderParameter(
                System.Drawing.Imaging.Encoder.Quality,
                quality);
            bitmap.Save(path, encoder, parameters);
        }
    }

    private static void WriteReport(string path, StressReport report)
    {
        using (var output = new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.Read))
        {
            var serializer = new DataContractJsonSerializer(
                typeof(StressReport),
                new DataContractJsonSerializerSettings
                {
                    UseSimpleDictionaryFormat = true
                });
            serializer.WriteObject(output, report);
        }
    }

    private static void PrintReport(
        StressReport report,
        string reportPath,
        bool strict)
    {
        Console.WriteLine(
            "hundred-batch: imported={0}; processed={1}; core-aligned={2}; " +
            "ui-aligned={3}; failures={4}; concurrency={5}; " +
            "alignment-confidence={6:0.000}/{7:0.000}/{8:0.000}",
            report.ImportedPages,
            report.ProcessedPages,
            report.CoreAlignmentSuccesses,
            report.UiAlignmentSuccesses,
            report.PipelineFailures,
            report.Concurrency,
            report.MinimumAlignmentConfidence,
            report.AverageAlignmentConfidence,
            report.MaximumAlignmentConfidence);
        Console.WriteLine(
            "reproducibility: seed={0}; template-sha256={1}; " +
            "manifest-sha256={2}; pages-sha256={3}",
            report.Seed,
            report.TemplateSha256,
            report.ManifestSha256,
            report.PagesAggregateSha256);
        Console.WriteLine(
            "timing: import={0}ms; pipeline={1}ms; statistics={2}ms; " +
            "total={3}ms; throughput={4:0.00} pages/s; p95={5}ms",
            report.ImportMilliseconds,
            report.AlignmentAndClassificationMilliseconds,
            report.StatisticsMilliseconds,
            report.TotalMilliseconds,
            report.PagesPerSecond,
            report.P95PageMilliseconds);
        Console.WriteLine(
            "stages: align={0}ms; consensus={1}ms; classify={2}ms",
            report.AlignmentMilliseconds,
            report.ConsensusMilliseconds,
            report.ClassificationMilliseconds);
        Console.WriteLine(
            "page-artwork-mask: enabled={0}; pages={1}; stable-pixels={2}; " +
            "candidate-components={3}; stable-components={4}; total={5}ms",
            report.PageArtworkMaskEnabled ? "yes" : "no",
            report.PageArtworkPages,
            report.PageArtworkStablePixels,
            report.PageArtworkCandidateComponents,
            report.PageArtworkStableComponents,
            report.PageArtworkMilliseconds);
        Console.WriteLine(
            "per-page-anchor: enabled={0}; attempted={1}; exact={2}; " +
            "fallback={3}; label-matches={4}/{5}; total={6}ms; " +
            "average={7:0.0}ms",
            report.PerPageAnchorEnabled ? "yes" : "no",
            report.AttemptedPages,
            report.ExactPages,
            report.FallbackPages,
            report.TotalLabelMatches,
            report.ExpectedLabelComparisons,
            report.PerPageAnchorMilliseconds,
            report.AverageMilliseconds);
        foreach (string detail in report.PerPageAnchorDetails)
        {
            Console.WriteLine("per-page-anchor-detail=" + detail);
        }
        Console.WriteLine(
            "consensus: enabled={0}; built={1}; stable-fraction={2:0.00}; " +
            "samples={3}/{4}/{5}; stable-pixels={6}; size={7}x{8}; " +
            "dilation={9}px; ui-confidence-only={10}; " +
            "classification-padding={11:0.000}",
            report.ConsensusEnabled ? "yes" : "no",
            report.ConsensusMaskBuilt ? "yes" : "no",
            report.ConsensusStableFraction,
            report.ConsensusAcceptedSamples,
            report.ConsensusSelectedSamples,
            report.ConsensusCandidateImages,
            report.ConsensusStablePixels,
            report.ConsensusWidth,
            report.ConsensusHeight,
            report.ConsensusDilationRadius,
            report.ConsensusUiConfidenceOnly ? "yes" : "no",
            report.ClassificationVerticalPadding);
        Console.WriteLine(
            "consensus-components: observed={0}; printed-candidates={1}; " +
            "rejected={2}; clusters={3}; max-hits={4}; stable={5}; " +
            "match-tolerance={6}px; filled-threshold={7:0.00}; " +
            "background-ink-threshold={8:0.00}",
            report.ConsensusObservedComponents,
            report.ConsensusCandidatePrintedComponents,
            report.ConsensusRejectedComponents,
            report.ConsensusComponentClusters,
            report.ConsensusMaximumClusterPageHits,
            report.ConsensusStableComponents,
            report.ConsensusComponentTolerancePixels,
            report.ConsensusFilledComponentThreshold,
            report.ConsensusBackgroundInkThreshold);
        Console.WriteLine(
            "question-anchor-localization: matched={0}/{1}; detected={2}; " +
            "recall={3:0.0%}; precision={4:0.0%}; f1={5:0.0%}; " +
            "bounds-applied={6}; layout-fallback={7}; ocr={8}",
            report.QuestionAnchorLabelMatches,
            report.QuestionAnchorExpected,
            report.QuestionAnchorDetected,
            report.QuestionAnchorRecall,
            report.QuestionAnchorPrecision,
            report.QuestionAnchorF1,
            report.QuestionAnchorBoundsApplied ? "yes" : "no",
            report.QuestionAnchorUsedLayoutFallback ? "yes" : "no",
            report.QuestionAnchorOcrAvailable ? "yes" : "no");
        foreach (string detail in report.QuestionAnchorDetails)
        {
            Console.WriteLine("anchor=" + detail);
        }
        Console.WriteLine(
            "anchor-geometry-vs-manual: matched={0}; y-boundary-mae={1:0.0000} " +
            "({2:0.00}px); y-boundary-max={3:0.0000} ({4:0.00}px); " +
            "mean-iou={5:0.0%}",
            report.QuestionAnchorGeometryMatches,
            report.QuestionAnchorBoundaryMae,
            report.QuestionAnchorBoundaryMaePixels,
            report.QuestionAnchorBoundaryMaxError,
            report.QuestionAnchorBoundaryMaxErrorPixels,
            report.QuestionAnchorMeanIou);
        Console.WriteLine(
            "legacy-question-detector: matched={0}/{1}; detected={2}; " +
            "recall={3:0.0%}; precision={4:0.0%}; f1={5:0.0%}; " +
            "confidence={6:0.000}; columns={7}; iou-threshold={8:0.00}",
            report.QuestionLocalizationMatched,
            report.QuestionLocalizationExpected,
            report.QuestionLocalizationDetected,
            report.QuestionLocalizationRate,
            report.QuestionLocalizationPrecision,
            report.QuestionLocalizationF1,
            report.QuestionDetectionConfidence,
            report.QuestionDetectionColumns,
            QuestionLocalizationIouThreshold);
        foreach (string detail in report.QuestionLocalizationDetails)
        {
            Console.WriteLine("localization=" + detail);
        }
        Console.WriteLine(
            "memory: peak-working-set={0:0.0}MB; processor-time={1:0.00}s",
            report.PeakWorkingSetMegabytes,
            report.ProcessorTimeSeconds);
        Console.WriteLine(
            "classification: items={0}; mismatches={1}; unresolved={2}; " +
            "expected-stat-mismatch-questions={3}; " +
            "internal-stat-mismatch-questions={4}; anomalies={5}",
            report.ExpectedItems,
            report.DecisionMismatches,
            report.UnresolvedItems,
            report.StatisticsMismatchQuestions,
            report.InternalStatisticsMismatchQuestions,
            report.StatisticsAnomalies);
        Console.WriteLine(
            "q10-preprinted-red: no-mark={0}; false-positive={1}; " +
            "unresolved={2}; affected-rate={3:0.0%}; marks={4}",
            report.Q10NoMarkCases,
            report.Q10NoMarkFalsePositives,
            report.Q10NoMarkUnresolved,
            report.Q10NoMarkFalsePositiveRate,
            String.Join(",", report.Q10NoneActualMarks.ToArray()));
        foreach (QuestionReport question in report.Questions)
        {
            Console.WriteLine(
                "question={0}; expected={1}/{2}; actual={3}/{4}; " +
                "unresolved={5}; mismatches={6}; stats-match={7}; " +
                "none-fp={8}/{9} ({10:0.0%}); " +
                "tick-decision={11}/{12}; tick-mark={13}/{12}; " +
                "tick-mismatches={14}",
                question.Question,
                question.ExpectedCorrect,
                question.ExpectedIncorrect,
                question.ActualCorrect,
                question.ActualIncorrect,
                question.Unresolved,
                question.DecisionMismatches,
                question.StatisticsMatch ? "yes" : "no",
                question.NoMarkFalsePositives,
                question.NoMarkCases,
                question.NoMarkFalsePositiveRate,
                question.TickCorrectDecisions,
                question.TickCases,
                question.TickDetectedAsTick,
                question.TickMismatches);
        }
        foreach (MarkReport mark in report.Marks)
        {
            Console.WriteLine(
                "mark={0}; cases={1}; expected-correct={2}; actual={3}/{4}; " +
                "unresolved={5}; mismatches={6}; detected={7}",
                mark.ExpectedMark,
                mark.Cases,
                mark.ExpectedCorrect,
                mark.ActualCorrect,
                mark.ActualIncorrect,
                mark.Unresolved,
                mark.DecisionMismatches,
                String.Join(",", mark.ActualMarks.ToArray()));
        }
        foreach (QuestionMarkReport cell in report.QuestionMarks)
        {
            Console.WriteLine(
                "question-mark={0}x{1}; cases={2}; decision-match={3}; " +
                "mismatch={4}; actual={5}/{6}; unresolved={7}; shapes={8}",
                cell.Question,
                cell.ExpectedMark,
                cell.Cases,
                cell.DecisionMatches,
                cell.DecisionMismatches,
                cell.ActualCorrect,
                cell.ActualIncorrect,
                cell.Unresolved,
                String.Join(",", cell.ActualMarks.ToArray()));
        }
        foreach (string error in report.Errors)
        {
            Console.WriteLine("error=" + error);
        }
        foreach (string diagnostic in report.TickFailureDiagnostics)
        {
            Console.WriteLine("tick-diagnostic=" + diagnostic);
        }
        Console.WriteLine(
            "target: structural={0}; strict={1}; mode={2}",
            report.StructuralTargetPassed ? "PASS" : "FAIL",
            report.StrictTargetPassed ? "PASS" : "FAIL",
            (strict ? "strict-" : String.Empty) +
            (report.ConsensusEnabled
                ? "consensus-" +
                  report.ConsensusStableFraction.ToString(
                      "0.00",
                      CultureInfo.InvariantCulture)
                : "no-consensus"));
        Console.WriteLine("report=" + reportPath);
    }
}
