using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace ExerciseMarkAnalyzer.Core
{
    [DataContract]
    public struct NormalizedRectangle
    {
        public NormalizedRectangle(double x, double y, double width, double height)
            : this()
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        [DataMember(Order = 1)]
        public double X { get; set; }

        [DataMember(Order = 2)]
        public double Y { get; set; }

        [DataMember(Order = 3)]
        public double Width { get; set; }

        [DataMember(Order = 4)]
        public double Height { get; set; }

        [IgnoreDataMember]
        public double Right { get { return X + Width; } }

        [IgnoreDataMember]
        public double Bottom { get { return Y + Height; } }

        [IgnoreDataMember]
        public bool IsEmpty { get { return Width <= 0.0 || Height <= 0.0; } }

        public NormalizedRectangle Clamp()
        {
            var left = Math.Max(0.0, Math.Min(1.0, X));
            var top = Math.Max(0.0, Math.Min(1.0, Y));
            var right = Math.Max(left, Math.Min(1.0, Right));
            var bottom = Math.Max(top, Math.Min(1.0, Bottom));
            return new NormalizedRectangle(left, top, right - left, bottom - top);
        }
    }

    [DataContract]
    public struct NormalizedPoint
    {
        public NormalizedPoint(double x, double y)
            : this()
        {
            X = x;
            Y = y;
        }

        [DataMember(Order = 1)]
        public double X { get; set; }

        [DataMember(Order = 2)]
        public double Y { get; set; }
    }

    [DataContract]
    public enum QuestionEvaluationMode
    {
        [EnumMember]
        Auto = 0,
        [EnumMember]
        MultipleAnswerAreas = 1,
        [EnumMember]
        WholeQuestion = 2
    }

    [DataContract]
    public sealed class QuestionRegion
    {
        public QuestionRegion()
        {
            Id = Guid.NewGuid().ToString("N");
            Number = string.Empty;
            DisplayName = string.Empty;
            Enabled = true;
            EvaluationMode = QuestionEvaluationMode.Auto;
            AnswerAreas = new List<QuestionRegion>();
        }

        [DataMember(Order = 1)]
        public string Id { get; set; }

        [DataMember(Order = 2)]
        public string Number { get; set; }

        [DataMember(Order = 3)]
        public string DisplayName { get; set; }

        [DataMember(Order = 4)]
        public int SortOrder { get; set; }

        [DataMember(Order = 5)]
        public NormalizedRectangle Bounds { get; set; }

        [DataMember(Order = 6)]
        public bool Enabled { get; set; }

        [DataMember(Order = 7, EmitDefaultValue = false)]
        public string Notes { get; set; }

        [DataMember(Order = 8)]
        public QuestionEvaluationMode EvaluationMode { get; set; }

        [DataMember(Order = 9)]
        public List<QuestionRegion> AnswerAreas { get; set; }

        [DataMember(Order = 10, EmitDefaultValue = false)]
        public string ParentQuestionId { get; set; }

        [DataMember(Order = 11)]
        public bool IsAnswerArea { get; set; }
    }

    [DataContract]
    public sealed class AlignmentProfile
    {
        public AlignmentProfile()
        {
            ReferenceCorners = new List<NormalizedPoint>();
            FeaturePoints = new List<NormalizedPoint>();
            MinimumConfidence = 0.45;
        }

        [DataMember(Order = 1)]
        public List<NormalizedPoint> ReferenceCorners { get; set; }

        [DataMember(Order = 2)]
        public List<NormalizedPoint> FeaturePoints { get; set; }

        [DataMember(Order = 3)]
        public double MinimumConfidence { get; set; }

        [DataMember(Order = 4)]
        public bool AllowPerspectiveCorrection { get; set; }

        [DataMember(Order = 5)]
        public bool AllowAutomaticRotation { get; set; }
    }

    [DataContract]
    public sealed class TemplateDefinition
    {
        public TemplateDefinition()
        {
            Id = Guid.NewGuid().ToString("N");
            Name = string.Empty;
            Version = 1;
            CreatedUtc = DateTime.UtcNow;
            UpdatedUtc = CreatedUtc;
            Questions = new List<QuestionRegion>();
            Alignment = new AlignmentProfile
            {
                AllowAutomaticRotation = true,
                AllowPerspectiveCorrection = true
            };
        }

        [DataMember(Order = 1)]
        public string Id { get; set; }

        [DataMember(Order = 2)]
        public string Name { get; set; }

        [DataMember(Order = 3)]
        public int Version { get; set; }

        [DataMember(Order = 4)]
        public string ReferenceImagePath { get; set; }

        [DataMember(Order = 5)]
        public int ReferencePixelWidth { get; set; }

        [DataMember(Order = 6)]
        public int ReferencePixelHeight { get; set; }

        [DataMember(Order = 7)]
        public List<QuestionRegion> Questions { get; set; }

        [DataMember(Order = 8)]
        public AlignmentProfile Alignment { get; set; }

        [DataMember(Order = 9)]
        public DateTime CreatedUtc { get; set; }

        [DataMember(Order = 10)]
        public DateTime UpdatedUtc { get; set; }

        [DataMember(Order = 11, EmitDefaultValue = false)]
        public string Notes { get; set; }
    }

    [DataContract]
    public enum PageProcessingStatus
    {
        [EnumMember]
        Pending = 0,
        [EnumMember]
        Processing = 1,
        [EnumMember]
        Completed = 2,
        [EnumMember]
        Failed = 3,
        [EnumMember]
        Cancelled = 4
    }

    [DataContract]
    public enum QuestionDecision
    {
        [EnumMember]
        Unknown = 0,
        [EnumMember]
        Correct = 1,
        [EnumMember]
        Incorrect = 2
    }

    [DataContract]
    public enum RedMarkKind
    {
        [EnumMember]
        Unknown = 0,
        [EnumMember]
        None = 1,
        [EnumMember]
        Tick = 2,
        [EnumMember]
        Cross = 3,
        [EnumMember]
        PartialTickOrCross = 4,
        [EnumMember]
        Circle = 5,
        [EnumMember]
        DoubleCircle = 6,
        [EnumMember]
        QuestionMark = 7,
        [EnumMember]
        OtherErrorMark = 8,
        [EnumMember]
        CorrectAnnotation = 9
    }

    [DataContract]
    public sealed class AlignmentResult
    {
        public AlignmentResult()
        {
            Homography = new List<double>();
            DetectedCorners = new List<NormalizedPoint>();
        }

        [DataMember(Order = 1)]
        public bool IsSuccessful { get; set; }

        [DataMember(Order = 2)]
        public double Confidence { get; set; }

        [DataMember(Order = 3)]
        public int RotationDegrees { get; set; }

        [DataMember(Order = 4)]
        public List<double> Homography { get; set; }

        [DataMember(Order = 5)]
        public List<NormalizedPoint> DetectedCorners { get; set; }

        [DataMember(Order = 6, EmitDefaultValue = false)]
        public string CacheKey { get; set; }

        [DataMember(Order = 7, EmitDefaultValue = false)]
        public string Warning { get; set; }
    }

    [DataContract]
    public sealed class QuestionResult
    {
        public QuestionResult()
        {
            Id = Guid.NewGuid().ToString("N");
            Decision = QuestionDecision.Unknown;
            RecognizedUtc = DateTime.UtcNow;
        }

        [DataMember(Order = 1)]
        public string Id { get; set; }

        [DataMember(Order = 2)]
        public string QuestionId { get; set; }

        [DataMember(Order = 3)]
        public string QuestionNumber { get; set; }

        [DataMember(Order = 4)]
        public QuestionDecision Decision { get; set; }

        [DataMember(Order = 5)]
        public bool IsCorrect { get; set; }

        [DataMember(Order = 6)]
        public bool IsResolved { get; set; }

        [DataMember(Order = 7)]
        public double Confidence { get; set; }

        [DataMember(Order = 8)]
        public RedMarkKind MarkKind { get; set; }

        [DataMember(Order = 9, EmitDefaultValue = false)]
        public string CropImagePath { get; set; }

        [DataMember(Order = 10, EmitDefaultValue = false)]
        public string RecognitionNote { get; set; }

        [DataMember(Order = 11)]
        public bool WasManuallyCorrected { get; set; }

        [DataMember(Order = 12, EmitDefaultValue = false)]
        public bool? OriginalIsCorrect { get; set; }

        [DataMember(Order = 13, EmitDefaultValue = false)]
        public string ManualCorrectionNote { get; set; }

        [DataMember(Order = 14)]
        public DateTime RecognizedUtc { get; set; }

        [DataMember(Order = 15, EmitDefaultValue = false)]
        public DateTime? CorrectedUtc { get; set; }

        [DataMember(Order = 16, EmitDefaultValue = false)]
        public string ParentQuestionId { get; set; }

        [DataMember(Order = 17)]
        public bool IsAnswerArea { get; set; }

        [DataMember(Order = 18)]
        public bool RequiresReview { get; set; }

        [DataMember(Order = 19)]
        public QuestionDecision WholeQuestionGuardDecision { get; set; }

        [DataMember(Order = 20)]
        public double WholeQuestionGuardConfidence { get; set; }

        [DataMember(Order = 21)]
        public RedMarkKind WholeQuestionGuardMarkKind { get; set; }

        [DataMember(Order = 22)]
        public bool WholeQuestionGuardRequiresReview { get; set; }

        public void SetAutomaticDecision(QuestionDecision decision)
        {
            Decision = decision;
            IsResolved = decision != QuestionDecision.Unknown;
            IsCorrect = decision == QuestionDecision.Correct;
            RecognizedUtc = DateTime.UtcNow;
        }

        public void SetManualDecision(bool isCorrect, string note)
        {
            if (!WasManuallyCorrected)
            {
                OriginalIsCorrect = IsResolved ? (bool?)IsCorrect : null;
            }

            IsCorrect = isCorrect;
            IsResolved = true;
            Decision = isCorrect ? QuestionDecision.Correct : QuestionDecision.Incorrect;
            WasManuallyCorrected = true;
            ManualCorrectionNote = note;
            CorrectedUtc = DateTime.UtcNow;
        }
    }

    [DataContract]
    public sealed class ImportedPage
    {
        public ImportedPage()
        {
            Id = Guid.NewGuid().ToString("N");
            StudentName = string.Empty;
        }

        [DataMember(Order = 1)]
        public string Id { get; set; }

        [DataMember(Order = 2)]
        public string SourcePath { get; set; }

        [DataMember(Order = 3)]
        public string ImagePath { get; set; }

        [DataMember(Order = 4)]
        public string StudentName { get; set; }

        [DataMember(Order = 5)]
        public int SourcePageNumber { get; set; }

        [DataMember(Order = 6)]
        public bool IsPdfPage { get; set; }

        [DataMember(Order = 7)]
        public bool WasOrientationCorrected { get; set; }

        [DataMember(Order = 8)]
        public int PixelWidth { get; set; }

        [DataMember(Order = 9)]
        public int PixelHeight { get; set; }
    }

    [DataContract]
    public sealed class StudentPage
    {
        public StudentPage()
        {
            Id = Guid.NewGuid().ToString("N");
            StudentName = string.Empty;
            Status = PageProcessingStatus.Pending;
            QuestionResults = new List<QuestionResult>();
            Anomalies = new List<AnomalyRecord>();
        }

        [DataMember(Order = 1)]
        public string Id { get; set; }

        [DataMember(Order = 2)]
        public string StudentName { get; set; }

        [DataMember(Order = 3, EmitDefaultValue = false)]
        public string StudentNumber { get; set; }

        [DataMember(Order = 4)]
        public string SourcePath { get; set; }

        [DataMember(Order = 5)]
        public string ImagePath { get; set; }

        [DataMember(Order = 6)]
        public int SourcePageNumber { get; set; }

        [DataMember(Order = 7)]
        public PageProcessingStatus Status { get; set; }

        [DataMember(Order = 8)]
        public AlignmentResult Alignment { get; set; }

        [DataMember(Order = 9)]
        public List<QuestionResult> QuestionResults { get; set; }

        [DataMember(Order = 10)]
        public List<AnomalyRecord> Anomalies { get; set; }

        [DataMember(Order = 11)]
        public bool IsExcluded { get; set; }

        [DataMember(Order = 12, EmitDefaultValue = false)]
        public string FailureMessage { get; set; }
    }

    [DataContract]
    public sealed class ManualCorrectionRecord
    {
        [DataMember(Order = 1)]
        public string StudentPageId { get; set; }

        [DataMember(Order = 2)]
        public string StudentName { get; set; }

        [DataMember(Order = 3)]
        public string QuestionId { get; set; }

        [DataMember(Order = 4)]
        public string QuestionNumber { get; set; }

        [DataMember(Order = 5, EmitDefaultValue = false)]
        public bool? PreviousValue { get; set; }

        [DataMember(Order = 6)]
        public bool CorrectedValue { get; set; }

        [DataMember(Order = 7)]
        public DateTime CorrectedUtc { get; set; }

        [DataMember(Order = 8, EmitDefaultValue = false)]
        public string Note { get; set; }
    }

    [DataContract]
    public sealed class BatchProject
    {
        public BatchProject()
        {
            Id = Guid.NewGuid().ToString("N");
            Name = string.Empty;
            CreatedUtc = DateTime.UtcNow;
            UpdatedUtc = CreatedUtc;
            StudentPages = new List<StudentPage>();
            ManualCorrections = new List<ManualCorrectionRecord>();
            Anomalies = new List<AnomalyRecord>();
            LowConfidenceThreshold = 0.55;
        }

        [DataMember(Order = 1)]
        public string Id { get; set; }

        [DataMember(Order = 2)]
        public string Name { get; set; }

        [DataMember(Order = 3)]
        public string TemplateId { get; set; }

        [DataMember(Order = 4)]
        public TemplateDefinition Template { get; set; }

        [DataMember(Order = 5)]
        public List<StudentPage> StudentPages { get; set; }

        [DataMember(Order = 6)]
        public List<ManualCorrectionRecord> ManualCorrections { get; set; }

        [DataMember(Order = 7)]
        public List<AnomalyRecord> Anomalies { get; set; }

        [DataMember(Order = 8)]
        public double LowConfidenceThreshold { get; set; }

        [DataMember(Order = 9)]
        public StatisticsSnapshot Statistics { get; set; }

        [DataMember(Order = 10)]
        public DateTime CreatedUtc { get; set; }

        [DataMember(Order = 11)]
        public DateTime UpdatedUtc { get; set; }
    }

    [DataContract]
    public sealed class QuestionSummary
    {
        [DataMember(Order = 1)]
        public string QuestionId { get; set; }

        [DataMember(Order = 2)]
        public string QuestionNumber { get; set; }

        [DataMember(Order = 3)]
        public string DisplayName { get; set; }

        [DataMember(Order = 4)]
        public int SortOrder { get; set; }

        [DataMember(Order = 5)]
        public int CorrectCount { get; set; }

        [DataMember(Order = 6)]
        public int IncorrectCount { get; set; }

        [DataMember(Order = 7)]
        public int UnresolvedCount { get; set; }

        [DataMember(Order = 8)]
        public int TotalStudents { get; set; }

        [DataMember(Order = 9)]
        public int EvaluatedCount { get; set; }

        [DataMember(Order = 10)]
        public double CorrectRate { get; set; }

        [DataMember(Order = 11)]
        public double ErrorRate { get; set; }

        [DataMember(Order = 12, EmitDefaultValue = false)]
        public string ParentQuestionId { get; set; }

        [DataMember(Order = 13)]
        public bool IsAnswerArea { get; set; }
    }

    [DataContract]
    public sealed class StudentSummary
    {
        [DataMember(Order = 1)]
        public string StudentPageId { get; set; }

        [DataMember(Order = 2)]
        public string StudentName { get; set; }

        [DataMember(Order = 3)]
        public string StudentNumber { get; set; }

        [DataMember(Order = 4)]
        public int CorrectCount { get; set; }

        [DataMember(Order = 5)]
        public int IncorrectCount { get; set; }

        [DataMember(Order = 6)]
        public int UnresolvedCount { get; set; }

        [DataMember(Order = 7)]
        public int TotalQuestions { get; set; }

        [DataMember(Order = 8)]
        public int EvaluatedCount { get; set; }

        [DataMember(Order = 9)]
        public double CorrectRate { get; set; }

        [DataMember(Order = 10)]
        public double ErrorRate { get; set; }

        [DataMember(Order = 11)]
        public int AnomalyCount { get; set; }
    }

    [DataContract]
    public enum AnomalyKind
    {
        [EnumMember]
        Unknown = 0,
        [EnumMember]
        ImportFailed = 1,
        [EnumMember]
        AlignmentFailed = 2,
        [EnumMember]
        MissingQuestionResult = 3,
        [EnumMember]
        UncertainRecognition = 4,
        [EnumMember]
        LowConfidence = 5,
        [EnumMember]
        DuplicateQuestionResult = 6,
        [EnumMember]
        ProcessingFailed = 7,
        [EnumMember]
        ManualCorrection = 8
    }

    [DataContract]
    public sealed class AnomalyRecord
    {
        public AnomalyRecord()
        {
            Id = Guid.NewGuid().ToString("N");
            CreatedUtc = DateTime.UtcNow;
        }

        [DataMember(Order = 1)]
        public string Id { get; set; }

        [DataMember(Order = 2)]
        public AnomalyKind Kind { get; set; }

        [DataMember(Order = 3)]
        public string StudentPageId { get; set; }

        [DataMember(Order = 4)]
        public string StudentName { get; set; }

        [DataMember(Order = 5)]
        public string QuestionId { get; set; }

        [DataMember(Order = 6)]
        public string QuestionNumber { get; set; }

        [DataMember(Order = 7)]
        public string Message { get; set; }

        [DataMember(Order = 8)]
        public double Confidence { get; set; }

        [DataMember(Order = 9)]
        public bool RequiresReview { get; set; }

        [DataMember(Order = 10)]
        public DateTime CreatedUtc { get; set; }
    }

    [DataContract]
    public sealed class StatisticsSnapshot
    {
        public StatisticsSnapshot()
        {
            QuestionSummaries = new List<QuestionSummary>();
            StudentSummaries = new List<StudentSummary>();
            TopErrorQuestions = new List<QuestionSummary>();
            Anomalies = new List<AnomalyRecord>();
            CalculatedUtc = DateTime.UtcNow;
        }

        [DataMember(Order = 1)]
        public List<QuestionSummary> QuestionSummaries { get; set; }

        [DataMember(Order = 2)]
        public List<StudentSummary> StudentSummaries { get; set; }

        [DataMember(Order = 3)]
        public List<QuestionSummary> TopErrorQuestions { get; set; }

        [DataMember(Order = 4)]
        public List<AnomalyRecord> Anomalies { get; set; }

        [DataMember(Order = 5)]
        public int StudentCount { get; set; }

        [DataMember(Order = 6)]
        public int QuestionCount { get; set; }

        [DataMember(Order = 7)]
        public DateTime CalculatedUtc { get; set; }
    }

    [DataContract]
    public sealed class AlignmentCacheEntry
    {
        public AlignmentCacheEntry()
        {
            UpdatedUtc = DateTime.UtcNow;
        }

        [DataMember(Order = 1)]
        public string CacheKey { get; set; }

        [DataMember(Order = 2)]
        public string TemplateId { get; set; }

        [DataMember(Order = 3)]
        public string SourceFingerprint { get; set; }

        [DataMember(Order = 4)]
        public AlignmentResult Alignment { get; set; }

        [DataMember(Order = 5)]
        public DateTime UpdatedUtc { get; set; }
    }

    public static class StatisticsService
    {
        public static StatisticsSnapshot Calculate(BatchProject project)
        {
            if (project == null)
            {
                throw new ArgumentNullException("project");
            }

            var snapshot = new StatisticsSnapshot();
            var pages = (project.StudentPages ?? new List<StudentPage>())
                .Where(page => page != null && !page.IsExcluded)
                .ToList();
            var questions = GetQuestions(project, pages);
            var parentQuestions = questions
                .Where(question => !question.IsAnswerArea)
                .ToList();
            var threshold = project.LowConfidenceThreshold > 0.0
                ? project.LowConfidenceThreshold
                : 0.55;

            snapshot.StudentCount = pages.Count;
            snapshot.QuestionCount = parentQuestions.Count;
            CopyExistingAnomalies(project, pages, snapshot.Anomalies);

            var questionLookup = new Dictionary<string, QuestionSummary>(StringComparer.OrdinalIgnoreCase);
            var reportOrder = 0;
            foreach (var question in questions)
            {
                var summary = new QuestionSummary
                {
                    QuestionId = question.Id,
                    QuestionNumber = question.Number,
                    DisplayName = string.IsNullOrWhiteSpace(question.DisplayName)
                        ? question.Number
                        : question.DisplayName,
                    SortOrder = reportOrder++,
                    ParentQuestionId = question.ParentQuestionId,
                    IsAnswerArea = question.IsAnswerArea,
                    TotalStudents = pages.Count
                };
                snapshot.QuestionSummaries.Add(summary);
                if (!string.IsNullOrWhiteSpace(question.Id))
                {
                    questionLookup[question.Id] = summary;
                }
            }

            foreach (var page in pages)
            {
                var pageFailed = page.Status == PageProcessingStatus.Failed;
                var studentSummary = new StudentSummary
                {
                    StudentPageId = page.Id,
                    StudentName = page.StudentName,
                    StudentNumber = page.StudentNumber,
                    TotalQuestions = parentQuestions.Count
                };
                var results = IndexResults(page, snapshot.Anomalies);

                if (pageFailed)
                {
                    AddAnomaly(
                        snapshot.Anomalies,
                        AnomalyKind.ProcessingFailed,
                        page,
                        null,
                        string.IsNullOrWhiteSpace(page.FailureMessage)
                            ? "该学生页面处理失败。"
                            : page.FailureMessage,
                        0.0);
                }

                if (page.Alignment != null && !page.Alignment.IsSuccessful)
                {
                    AddAnomaly(
                        snapshot.Anomalies,
                        AnomalyKind.AlignmentFailed,
                        page,
                        null,
                        string.IsNullOrWhiteSpace(page.Alignment.Warning)
                            ? "页面未能可靠对齐模板。"
                            : page.Alignment.Warning,
                        page.Alignment.Confidence);
                }

                foreach (var question in questions)
                {
                    QuestionResult result;
                    if (string.IsNullOrWhiteSpace(question.Id) ||
                        !results.TryGetValue(question.Id, out result))
                    {
                        if (!question.IsAnswerArea)
                        {
                            studentSummary.UnresolvedCount++;
                        }
                        questionLookup[question.Id].UnresolvedCount++;
                        // A page-level processing failure already explains all of
                        // its missing results. Keep the unresolved counts, but do
                        // not flood the review list with one redundant record per
                        // question on the same failed page.
                        if (!pageFailed)
                        {
                            AddAnomaly(
                                snapshot.Anomalies,
                                AnomalyKind.MissingQuestionResult,
                                page,
                                question,
                                "未生成该题识别结果。",
                                0.0);
                        }
                        continue;
                    }

                    bool isCorrect;
                    if (!TryGetDecision(result, out isCorrect))
                    {
                        if (!question.IsAnswerArea)
                        {
                            studentSummary.UnresolvedCount++;
                        }
                        questionLookup[question.Id].UnresolvedCount++;
                        AddAnomaly(
                            snapshot.Anomalies,
                            AnomalyKind.UncertainRecognition,
                            page,
                            question,
                            string.IsNullOrWhiteSpace(result.RecognitionNote)
                                ? "该题识别结果不确定，需要复核。"
                                : result.RecognitionNote,
                            result.Confidence);
                        continue;
                    }

                    if (!question.IsAnswerArea)
                    {
                        studentSummary.EvaluatedCount++;
                    }
                    questionLookup[question.Id].EvaluatedCount++;
                    if (isCorrect)
                    {
                        if (!question.IsAnswerArea)
                        {
                            studentSummary.CorrectCount++;
                        }
                        questionLookup[question.Id].CorrectCount++;
                    }
                    else
                    {
                        if (!question.IsAnswerArea)
                        {
                            studentSummary.IncorrectCount++;
                        }
                        questionLookup[question.Id].IncorrectCount++;
                    }

                    if (!result.WasManuallyCorrected && result.Confidence < threshold)
                    {
                        AddAnomaly(
                            snapshot.Anomalies,
                            AnomalyKind.LowConfidence,
                            page,
                            question,
                            "识别置信度较低，建议复核。",
                            result.Confidence);
                    }
                }

                double studentCorrectRate;
                double studentErrorRate;
                SetRates(
                    studentSummary.EvaluatedCount,
                    studentSummary.CorrectCount,
                    studentSummary.IncorrectCount,
                    out studentCorrectRate,
                    out studentErrorRate);
                studentSummary.CorrectRate = studentCorrectRate;
                studentSummary.ErrorRate = studentErrorRate;
                studentSummary.AnomalyCount = snapshot.Anomalies.Count(
                    anomaly => string.Equals(
                        anomaly.StudentPageId,
                        page.Id,
                        StringComparison.OrdinalIgnoreCase));
                snapshot.StudentSummaries.Add(studentSummary);
            }

            foreach (var summary in snapshot.QuestionSummaries)
            {
                double correctRate;
                double errorRate;
                SetRates(
                    summary.EvaluatedCount,
                    summary.CorrectCount,
                    summary.IncorrectCount,
                    out correctRate,
                    out errorRate);
                summary.CorrectRate = correctRate;
                summary.ErrorRate = errorRate;
            }

            snapshot.QuestionSummaries = snapshot.QuestionSummaries
                .OrderBy(summary => summary.SortOrder)
                .ThenBy(summary => summary.QuestionNumber, NaturalStringComparer.Instance)
                .ToList();
            snapshot.StudentSummaries = snapshot.StudentSummaries
                .OrderBy(summary => summary.StudentName, NaturalStringComparer.Instance)
                .ToList();
            snapshot.TopErrorQuestions = snapshot.QuestionSummaries
                .Where(summary => !summary.IsAnswerArea)
                .OrderByDescending(summary => summary.ErrorRate)
                .ThenByDescending(summary => summary.IncorrectCount)
                .ThenBy(summary => summary.SortOrder)
                .Take(10)
                .ToList();
            snapshot.Anomalies = snapshot.Anomalies
                .OrderBy(anomaly => anomaly.StudentName, NaturalStringComparer.Instance)
                .ThenBy(anomaly => anomaly.QuestionNumber, NaturalStringComparer.Instance)
                .ThenBy(anomaly => anomaly.Kind)
                .ToList();
            snapshot.CalculatedUtc = DateTime.UtcNow;

            project.Statistics = snapshot;
            project.UpdatedUtc = DateTime.UtcNow;
            return snapshot;
        }

        public static StatisticsSnapshot ApplyManualCorrection(
            BatchProject project,
            string studentPageId,
            string questionId,
            bool isCorrect,
            string note)
        {
            if (project == null)
            {
                throw new ArgumentNullException("project");
            }
            if (string.IsNullOrWhiteSpace(studentPageId))
            {
                throw new ArgumentException("学生页面标识不能为空。", "studentPageId");
            }
            if (string.IsNullOrWhiteSpace(questionId))
            {
                throw new ArgumentException("题目标识不能为空。", "questionId");
            }

            var page = (project.StudentPages ?? new List<StudentPage>())
                .FirstOrDefault(item =>
                    item != null &&
                    string.Equals(item.Id, studentPageId, StringComparison.OrdinalIgnoreCase));
            if (page == null)
            {
                throw new KeyNotFoundException("未找到指定的学生页面。");
            }

            var templateQuestions =
                project.Template == null ||
                project.Template.Questions == null
                    ? new List<QuestionRegion>()
                    : project.Template.Questions;
            var question = QuestionEvaluationService.FindRegion(
                templateQuestions,
                questionId);
            if (question == null)
            {
                throw new KeyNotFoundException("未找到指定题目。");
            }

            if (page.QuestionResults == null)
            {
                page.QuestionResults = new List<QuestionResult>();
            }
            var result = page.QuestionResults.FirstOrDefault(item =>
                item != null &&
                string.Equals(item.QuestionId, questionId, StringComparison.OrdinalIgnoreCase));
            if (result == null)
            {
                result = new QuestionResult
                {
                    QuestionId = question.Id,
                    QuestionNumber = question.Number,
                    ParentQuestionId =
                        question.ParentQuestionId,
                    IsAnswerArea =
                        question.IsAnswerArea
                };
                page.QuestionResults.Add(result);
            }

            bool previousDecision;
            var hadPreviousDecision = TryGetDecision(result, out previousDecision);
            result.SetManualDecision(isCorrect, note);

            if (question.IsAnswerArea &&
                !string.IsNullOrWhiteSpace(
                    question.ParentQuestionId))
            {
                QuestionRegion parent =
                    templateQuestions.FirstOrDefault(item =>
                        item != null &&
                        string.Equals(
                            item.Id,
                            question.ParentQuestionId,
                            StringComparison.OrdinalIgnoreCase));
                if (parent != null)
                {
                    QuestionResult existingParent =
                        page.QuestionResults.FirstOrDefault(item =>
                            item != null &&
                            string.Equals(
                                item.QuestionId,
                                parent.Id,
                                StringComparison.OrdinalIgnoreCase));
                    List<QuestionResult> childResults =
                        page.QuestionResults.Where(item =>
                            item != null &&
                            item.IsAnswerArea &&
                            string.Equals(
                                item.ParentQuestionId,
                                parent.Id,
                                StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    QuestionResult aggregate =
                        QuestionEvaluationService.Reaggregate(
                            parent,
                            childResults,
                            existingParent);
                    if (existingParent != null)
                    {
                        page.QuestionResults.Remove(
                            existingParent);
                    }
                    page.QuestionResults.Add(aggregate);
                }
            }
            if (project.ManualCorrections == null)
            {
                project.ManualCorrections = new List<ManualCorrectionRecord>();
            }
            project.ManualCorrections.Add(new ManualCorrectionRecord
            {
                StudentPageId = page.Id,
                StudentName = page.StudentName,
                QuestionId = question.Id,
                QuestionNumber = question.Number,
                PreviousValue = hadPreviousDecision ? (bool?)previousDecision : null,
                CorrectedValue = isCorrect,
                CorrectedUtc = DateTime.UtcNow,
                Note = note
            });

            return Calculate(project);
        }

        private static List<QuestionRegion> GetQuestions(
            BatchProject project,
            IList<StudentPage> pages)
        {
            if (project.Template != null && project.Template.Questions != null)
            {
                return QuestionEvaluationService
                    .ExpandQuestions(
                        project.Template.Questions
                            .Where(question =>
                                question != null &&
                                question.Enabled)
                            .OrderBy(question =>
                                question.SortOrder)
                            .ThenBy(question =>
                                question.Number,
                                NaturalStringComparer.Instance))
                    .ToList();
            }

            return pages
                .SelectMany(page => page.QuestionResults ?? new List<QuestionResult>())
                .Where(result => result != null && !string.IsNullOrWhiteSpace(result.QuestionId))
                .GroupBy(result => result.QuestionId, StringComparer.OrdinalIgnoreCase)
                .Select((group, index) => new QuestionRegion
                {
                    Id = group.Key,
                    Number = group.First().QuestionNumber,
                    DisplayName = group.First().QuestionNumber,
                    SortOrder = index,
                    ParentQuestionId =
                        group.First().ParentQuestionId,
                    IsAnswerArea =
                        group.First().IsAnswerArea,
                    Enabled = true
                })
                .OrderBy(question => question.Number, NaturalStringComparer.Instance)
                .ToList();
        }

        private static Dictionary<string, QuestionResult> IndexResults(
            StudentPage page,
            IList<AnomalyRecord> anomalies)
        {
            var result = new Dictionary<string, QuestionResult>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in page.QuestionResults ?? new List<QuestionResult>())
            {
                if (item == null || string.IsNullOrWhiteSpace(item.QuestionId))
                {
                    continue;
                }

                if (result.ContainsKey(item.QuestionId))
                {
                    AddAnomaly(
                        anomalies,
                        AnomalyKind.DuplicateQuestionResult,
                        page,
                        new QuestionRegion
                        {
                            Id = item.QuestionId,
                            Number = item.QuestionNumber
                        },
                        "同一学生存在重复的题目识别结果，统计采用第一条。",
                        item.Confidence);
                    continue;
                }

                result.Add(item.QuestionId, item);
            }
            return result;
        }

        private static bool TryGetDecision(QuestionResult result, out bool isCorrect)
        {
            isCorrect = false;
            if (result == null)
            {
                return false;
            }

            if (result.WasManuallyCorrected || result.IsResolved)
            {
                isCorrect = result.IsCorrect;
                return true;
            }
            if (result.Decision == QuestionDecision.Correct)
            {
                isCorrect = true;
                return true;
            }
            if (result.Decision == QuestionDecision.Incorrect)
            {
                isCorrect = false;
                return true;
            }
            return false;
        }

        private static void SetRates(
            int evaluatedCount,
            int correctCount,
            int incorrectCount,
            out double correctRate,
            out double errorRate)
        {
            if (evaluatedCount <= 0)
            {
                correctRate = 0.0;
                errorRate = 0.0;
                return;
            }
            correctRate = (double)correctCount / evaluatedCount;
            errorRate = (double)incorrectCount / evaluatedCount;
        }

        private static void CopyExistingAnomalies(
            BatchProject project,
            IEnumerable<StudentPage> pages,
            IList<AnomalyRecord> destination)
        {
            foreach (var anomaly in project.Anomalies ?? new List<AnomalyRecord>())
            {
                if (anomaly != null)
                {
                    AddExistingAnomaly(destination, anomaly);
                }
            }
            foreach (var page in pages)
            {
                foreach (var anomaly in page.Anomalies ?? new List<AnomalyRecord>())
                {
                    if (anomaly == null)
                    {
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(anomaly.StudentPageId))
                    {
                        anomaly.StudentPageId = page.Id;
                    }
                    if (string.IsNullOrWhiteSpace(anomaly.StudentName))
                    {
                        anomaly.StudentName = page.StudentName;
                    }
                    AddExistingAnomaly(destination, anomaly);
                }
            }
        }

        private static void AddAnomaly(
            IList<AnomalyRecord> destination,
            AnomalyKind kind,
            StudentPage page,
            QuestionRegion question,
            string message,
            double confidence)
        {
            var anomaly = new AnomalyRecord
            {
                Kind = kind,
                StudentPageId = page == null ? null : page.Id,
                StudentName = page == null ? null : page.StudentName,
                QuestionId = question == null ? null : question.Id,
                QuestionNumber = question == null ? null : question.Number,
                Message = message,
                Confidence = confidence,
                RequiresReview = true
            };
            AddExistingAnomaly(destination, anomaly);
        }

        private static void AddExistingAnomaly(
            IList<AnomalyRecord> destination,
            AnomalyRecord anomaly)
        {
            if (anomaly == null)
            {
                return;
            }

            var alreadyPresent = destination.Any(item =>
                item != null &&
                item.Kind == anomaly.Kind &&
                string.Equals(
                    item.StudentPageId ?? string.Empty,
                    anomaly.StudentPageId ?? string.Empty,
                    StringComparison.OrdinalIgnoreCase) &&
                string.Equals(
                    item.QuestionId ?? string.Empty,
                    anomaly.QuestionId ?? string.Empty,
                    StringComparison.OrdinalIgnoreCase));
            if (!alreadyPresent)
            {
                destination.Add(anomaly);
            }
        }
    }

    public sealed class NaturalStringComparer : IComparer<string>
    {
        public static readonly NaturalStringComparer Instance = new NaturalStringComparer();

        private NaturalStringComparer()
        {
        }

        public int Compare(string left, string right)
        {
            if (ReferenceEquals(left, right))
            {
                return 0;
            }
            if (left == null)
            {
                return -1;
            }
            if (right == null)
            {
                return 1;
            }

            var leftIndex = 0;
            var rightIndex = 0;
            while (leftIndex < left.Length && rightIndex < right.Length)
            {
                if (char.IsDigit(left[leftIndex]) && char.IsDigit(right[rightIndex]))
                {
                    var leftZeroStart = leftIndex;
                    var rightZeroStart = rightIndex;
                    while (leftZeroStart < left.Length && left[leftZeroStart] == '0')
                    {
                        leftZeroStart++;
                    }
                    while (rightZeroStart < right.Length && right[rightZeroStart] == '0')
                    {
                        rightZeroStart++;
                    }

                    var leftEnd = leftZeroStart;
                    var rightEnd = rightZeroStart;
                    while (leftEnd < left.Length && char.IsDigit(left[leftEnd]))
                    {
                        leftEnd++;
                    }
                    while (rightEnd < right.Length && char.IsDigit(right[rightEnd]))
                    {
                        rightEnd++;
                    }

                    var leftDigits = leftEnd - leftZeroStart;
                    var rightDigits = rightEnd - rightZeroStart;
                    if (leftDigits != rightDigits)
                    {
                        return leftDigits.CompareTo(rightDigits);
                    }
                    var digitComparison = string.Compare(
                        left,
                        leftZeroStart,
                        right,
                        rightZeroStart,
                        leftDigits,
                        StringComparison.Ordinal);
                    if (digitComparison != 0)
                    {
                        return digitComparison;
                    }

                    var leftFullEnd = leftEnd;
                    var rightFullEnd = rightEnd;
                    if (leftDigits == 0)
                    {
                        while (leftFullEnd < left.Length && char.IsDigit(left[leftFullEnd]))
                        {
                            leftFullEnd++;
                        }
                    }
                    if (rightDigits == 0)
                    {
                        while (rightFullEnd < right.Length && char.IsDigit(right[rightFullEnd]))
                        {
                            rightFullEnd++;
                        }
                    }
                    var leftFullLength = leftFullEnd - leftIndex;
                    var rightFullLength = rightFullEnd - rightIndex;
                    if (leftFullLength != rightFullLength)
                    {
                        return leftFullLength.CompareTo(rightFullLength);
                    }
                    leftIndex = leftFullEnd;
                    rightIndex = rightFullEnd;
                    continue;
                }

                var characterComparison = char.ToUpperInvariant(left[leftIndex])
                    .CompareTo(char.ToUpperInvariant(right[rightIndex]));
                if (characterComparison != 0)
                {
                    return characterComparison;
                }
                leftIndex++;
                rightIndex++;
            }

            var lengthComparison = (left.Length - leftIndex).CompareTo(right.Length - rightIndex);
            return lengthComparison != 0
                ? lengthComparison
                : string.Compare(left, right, StringComparison.CurrentCultureIgnoreCase);
        }
    }

    [DataContract]
    public sealed class StudentNameRecognitionResult
    {
        [DataMember(Order = 1)]
        public string StudentName { get; set; }

        [DataMember(Order = 2)]
        public string StudentNumber { get; set; }

        [DataMember(Order = 3)]
        public double Confidence { get; set; }
    }

    [DataContract]
    public sealed class LearningAnalysisResult
    {
        public LearningAnalysisResult()
        {
            KnowledgePointSummaries = new List<KnowledgePointSummary>();
            Recommendations = new List<string>();
        }

        [DataMember(Order = 1)]
        public List<KnowledgePointSummary> KnowledgePointSummaries { get; set; }

        [DataMember(Order = 2)]
        public List<string> Recommendations { get; set; }
    }

    [DataContract]
    public sealed class KnowledgePointSummary
    {
        public KnowledgePointSummary()
        {
            QuestionIds = new List<string>();
        }

        [DataMember(Order = 1)]
        public string KnowledgePoint { get; set; }

        [DataMember(Order = 2)]
        public List<string> QuestionIds { get; set; }

        [DataMember(Order = 3)]
        public double MasteryRate { get; set; }
    }

    public interface IStudentNameRecognitionProvider
    {
        Task<StudentNameRecognitionResult> RecognizeAsync(
            ImportedPage page,
            CancellationToken cancellationToken);
    }

    public interface IQuestionRecognitionProvider
    {
        Task<IList<QuestionResult>> RecognizeAsync(
            TemplateDefinition template,
            StudentPage page,
            CancellationToken cancellationToken);
    }

    public interface ILearningAnalyticsProvider
    {
        Task<LearningAnalysisResult> AnalyzeAsync(
            BatchProject project,
            StatisticsSnapshot statistics,
            CancellationToken cancellationToken);
    }

    public interface IRecognitionFeedbackProvider
    {
        Task ObserveCorrectionAsync(
            TemplateDefinition template,
            StudentPage studentPage,
            QuestionResult correctedResult,
            ManualCorrectionRecord correction,
            CancellationToken cancellationToken);
    }

    public interface IPresentationExportProvider
    {
        Task ExportReviewPresentationAsync(
            BatchProject project,
            StatisticsSnapshot statistics,
            string outputPath,
            CancellationToken cancellationToken);
    }
}
