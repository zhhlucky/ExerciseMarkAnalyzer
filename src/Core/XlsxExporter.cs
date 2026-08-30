using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.IO.Packaging;
using System.Reflection;
using System.Text;
using System.Xml;

namespace ExerciseMarkAnalyzer.Core
{
    /// <summary>
    /// Small, dependency-free XLSX writer.  It intentionally uses inline strings
    /// and the Open Packaging API already shipped with .NET Framework/WindowsBase.
    /// </summary>
    public static class XlsxExporter
    {
        private const string SpreadsheetNamespace =
            "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string RelationshipNamespace =
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string OfficeDocumentRelationship =
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
        private const string WorksheetRelationship =
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
        private const string StylesRelationship =
            "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles";
        private const string WorkbookContentType =
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
        private const string WorksheetContentType =
            "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
        private const string StylesContentType =
            "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml";

        private static readonly string[] SheetNames =
        {
            "每题统计",
            "学生统计",
            "错误率排序",
            "识别异常"
        };

        /// <summary>
        /// Accepts the application's StatisticsSnapshot without coupling this
        /// infrastructure class to a particular revision of its DTOs.
        /// Expected collections are Questions, Students, TopErrors and Anomalies.
        /// Common alternative English/Chinese member names are also recognized.
        /// </summary>
        public static void Export(
            string filePath,
            StatisticsSnapshot statisticsSnapshot)
        {
            if (statisticsSnapshot == null)
            {
                throw new ArgumentNullException("statisticsSnapshot");
            }

            Export(filePath, (object)statisticsSnapshot);
        }

        public static void Export(string filePath, object statisticsSnapshot)
        {
            if (statisticsSnapshot == null)
            {
                throw new ArgumentNullException("statisticsSnapshot");
            }

            var workbookData = statisticsSnapshot as XlsxWorkbookData;
            if (workbookData != null)
            {
                Export(filePath, workbookData);
                return;
            }

            DataTable questions = CreateQuestionTable(GetCollection(
                statisticsSnapshot,
                "QuestionSummaries", "Questions", "QuestionStatistics",
                "QuestionStats", "Items", "题目统计"));
            DataTable students = CreateStudentTable(GetCollection(
                statisticsSnapshot,
                "StudentSummaries", "Students", "StudentStatistics",
                "StudentStats", "学生统计"));
            IEnumerable topSource = GetCollection(
                statisticsSnapshot,
                "TopErrorQuestions", "TopErrors", "ErrorRanking",
                "QuestionErrorRanking", "错误率排序");
            DataTable topErrors = topSource == null
                ? CreateTopErrorTableFromQuestions(questions)
                : CreateTopErrorTable(topSource);
            DataTable anomalies = CreateAnomalyTable(GetCollection(
                statisticsSnapshot,
                "Anomalies", "Exceptions", "RecognitionAnomalies",
                "AbnormalRecords", "识别异常"));

            Export(filePath, questions, students, topErrors, anomalies);
        }

        public static void Export(string filePath, XlsxWorkbookData data)
        {
            if (data == null)
            {
                throw new ArgumentNullException("data");
            }

            Export(
                filePath,
                data.QuestionStatistics,
                data.StudentStatistics,
                data.ErrorRanking,
                data.RecognitionAnomalies);
        }

        /// <summary>
        /// Lowest-level API. Column captions become Excel headers and CLR numeric
        /// values remain numeric. A column whose caption contains "率", "Rate",
        /// "Percent" or "置信度" is rendered as an Excel percentage.
        /// </summary>
        public static void Export(
            string filePath,
            DataTable questionStatistics,
            DataTable studentStatistics,
            DataTable errorRanking,
            DataTable recognitionAnomalies)
        {
            if (String.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("导出路径不能为空。", "filePath");
            }

            string fullPath = Path.GetFullPath(filePath);
            string directory = Path.GetDirectoryName(fullPath);
            if (!String.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            DataTable[] tables =
            {
                EnsureTable(questionStatistics, CreateEmptyQuestionTable),
                EnsureTable(studentStatistics, CreateEmptyStudentTable),
                EnsureTable(errorRanking, CreateEmptyTopErrorTable),
                EnsureTable(recognitionAnomalies, CreateEmptyAnomalyTable)
            };

            string temporaryPath = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                WritePackage(temporaryPath, tables);
                CommitFile(temporaryPath, fullPath);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    try
                    {
                        File.Delete(temporaryPath);
                    }
                    catch
                    {
                        // The successfully produced workbook must not be hidden by
                        // a failure to clean an abandoned temporary file.
                    }
                }
            }
        }

        private static DataTable EnsureTable(
            DataTable table,
            Func<DataTable> emptyTableFactory)
        {
            if (table == null || table.Columns.Count == 0)
            {
                return emptyTableFactory();
            }

            return table;
        }

        private static void CommitFile(string temporaryPath, string destinationPath)
        {
            if (!File.Exists(destinationPath))
            {
                File.Move(temporaryPath, destinationPath);
                return;
            }

            try
            {
                File.Replace(temporaryPath, destinationPath, null, true);
            }
            catch (PlatformNotSupportedException)
            {
                File.Copy(temporaryPath, destinationPath, true);
                File.Delete(temporaryPath);
            }
            catch (IOException)
            {
                // FAT/exFAT and some redirected folders do not support Replace.
                File.Copy(temporaryPath, destinationPath, true);
                File.Delete(temporaryPath);
            }
        }

        private static void WritePackage(string filePath, DataTable[] tables)
        {
            Uri workbookUri = PartUri("xl/workbook.xml");
            Uri stylesUri = PartUri("xl/styles.xml");

            using (Package package = Package.Open(
                filePath,
                FileMode.Create,
                FileAccess.ReadWrite,
                FileShare.None))
            {
                package.PackageProperties.Title = "练习批改统计";
                package.PackageProperties.Subject = "班级练习正确率与错误率";
                package.PackageProperties.Creator = "练习批改统计";
                package.PackageProperties.Created = DateTime.Now;

                PackagePart workbookPart = package.CreatePart(
                    workbookUri,
                    WorkbookContentType,
                    CompressionOption.Maximum);
                PackagePart stylesPart = package.CreatePart(
                    stylesUri,
                    StylesContentType,
                    CompressionOption.Maximum);

                package.CreateRelationship(
                    workbookUri,
                    TargetMode.Internal,
                    OfficeDocumentRelationship,
                    "rIdWorkbook");
                workbookPart.CreateRelationship(
                    new Uri("styles.xml", UriKind.Relative),
                    TargetMode.Internal,
                    StylesRelationship,
                    "rIdStyles");

                var sheetParts = new PackagePart[SheetNames.Length];
                for (int index = 0; index < SheetNames.Length; index++)
                {
                    string relativePath = "worksheets/sheet" +
                        (index + 1).ToString(CultureInfo.InvariantCulture) + ".xml";
                    Uri sheetUri = PartUri("xl/" + relativePath);
                    sheetParts[index] = package.CreatePart(
                        sheetUri,
                        WorksheetContentType,
                        CompressionOption.Maximum);
                    workbookPart.CreateRelationship(
                        new Uri(relativePath, UriKind.Relative),
                        TargetMode.Internal,
                        WorksheetRelationship,
                        "rIdSheet" + (index + 1).ToString(CultureInfo.InvariantCulture));
                }

                WriteStyles(stylesPart);
                WriteWorkbook(workbookPart);
                for (int index = 0; index < sheetParts.Length; index++)
                {
                    WriteWorksheet(sheetParts[index], tables[index]);
                }

                package.Flush();
            }
        }

        private static Uri PartUri(string relativePath)
        {
            return PackUriHelper.CreatePartUri(
                new Uri(relativePath, UriKind.Relative));
        }

        private static XmlWriter CreateXmlWriter(Stream stream)
        {
            return XmlWriter.Create(
                stream,
                new XmlWriterSettings
                {
                    Encoding = new UTF8Encoding(false),
                    Indent = false,
                    CloseOutput = false,
                    CheckCharacters = true
                });
        }

        private static void WriteWorkbook(PackagePart workbookPart)
        {
            using (Stream stream = workbookPart.GetStream(FileMode.Create, FileAccess.Write))
            using (XmlWriter writer = CreateXmlWriter(stream))
            {
                writer.WriteStartDocument(true);
                writer.WriteStartElement("workbook", SpreadsheetNamespace);
                writer.WriteAttributeString("xmlns", "r", null, RelationshipNamespace);

                writer.WriteStartElement("bookViews", SpreadsheetNamespace);
                writer.WriteStartElement("workbookView", SpreadsheetNamespace);
                writer.WriteAttributeString("activeTab", "0");
                writer.WriteAttributeString("showSheetTabs", "1");
                writer.WriteEndElement();
                writer.WriteEndElement();

                writer.WriteStartElement("sheets", SpreadsheetNamespace);
                for (int index = 0; index < SheetNames.Length; index++)
                {
                    writer.WriteStartElement("sheet", SpreadsheetNamespace);
                    writer.WriteAttributeString("name", SheetNames[index]);
                    writer.WriteAttributeString(
                        "sheetId",
                        (index + 1).ToString(CultureInfo.InvariantCulture));
                    writer.WriteAttributeString(
                        "r",
                        "id",
                        RelationshipNamespace,
                        "rIdSheet" + (index + 1).ToString(CultureInfo.InvariantCulture));
                    writer.WriteEndElement();
                }
                writer.WriteEndElement();

                writer.WriteStartElement("calcPr", SpreadsheetNamespace);
                writer.WriteAttributeString("calcId", "191029");
                writer.WriteAttributeString("fullCalcOnLoad", "1");
                writer.WriteEndElement();

                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
        }

        private static void WriteStyles(PackagePart stylesPart)
        {
            using (Stream stream = stylesPart.GetStream(FileMode.Create, FileAccess.Write))
            using (XmlWriter writer = CreateXmlWriter(stream))
            {
                writer.WriteStartDocument(true);
                writer.WriteStartElement("styleSheet", SpreadsheetNamespace);

                writer.WriteStartElement("fonts", SpreadsheetNamespace);
                writer.WriteAttributeString("count", "2");
                WriteFont(writer, false, "11", "微软雅黑", null);
                WriteFont(writer, true, "11", "微软雅黑", "FFFFFFFF");
                writer.WriteEndElement();

                writer.WriteStartElement("fills", SpreadsheetNamespace);
                writer.WriteAttributeString("count", "3");
                WritePatternFill(writer, "none", null);
                WritePatternFill(writer, "gray125", null);
                WritePatternFill(writer, "solid", "FF4472C4");
                writer.WriteEndElement();

                writer.WriteStartElement("borders", SpreadsheetNamespace);
                writer.WriteAttributeString("count", "2");
                WriteBorder(writer, false);
                WriteBorder(writer, true);
                writer.WriteEndElement();

                writer.WriteStartElement("cellStyleXfs", SpreadsheetNamespace);
                writer.WriteAttributeString("count", "1");
                WriteXf(writer, 0, 0, 0, 0, false, false);
                writer.WriteEndElement();

                writer.WriteStartElement("cellXfs", SpreadsheetNamespace);
                writer.WriteAttributeString("count", "5");
                WriteXf(writer, 0, 0, 0, 0, false, false); // normal
                WriteXf(writer, 0, 1, 2, 1, true, true);   // header
                WriteXf(writer, 10, 0, 0, 1, false, false); // percentage
                WriteXf(writer, 0, 0, 0, 1, false, false);  // bordered body
                WriteXf(writer, 0, 0, 0, 1, false, true);   // wrapped body
                writer.WriteEndElement();

                writer.WriteStartElement("cellStyles", SpreadsheetNamespace);
                writer.WriteAttributeString("count", "1");
                writer.WriteStartElement("cellStyle", SpreadsheetNamespace);
                writer.WriteAttributeString("name", "常规");
                writer.WriteAttributeString("xfId", "0");
                writer.WriteAttributeString("builtinId", "0");
                writer.WriteEndElement();
                writer.WriteEndElement();

                writer.WriteStartElement("tableStyles", SpreadsheetNamespace);
                writer.WriteAttributeString("count", "0");
                writer.WriteAttributeString("defaultTableStyle", "TableStyleMedium2");
                writer.WriteAttributeString("defaultPivotStyle", "PivotStyleLight16");
                writer.WriteEndElement();

                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
        }

        private static void WriteFont(
            XmlWriter writer,
            bool bold,
            string size,
            string name,
            string rgb)
        {
            writer.WriteStartElement("font", SpreadsheetNamespace);
            if (bold)
            {
                writer.WriteElementString("b", SpreadsheetNamespace, String.Empty);
            }
            if (!String.IsNullOrEmpty(rgb))
            {
                writer.WriteStartElement("color", SpreadsheetNamespace);
                writer.WriteAttributeString("rgb", rgb);
                writer.WriteEndElement();
            }
            writer.WriteStartElement("sz", SpreadsheetNamespace);
            writer.WriteAttributeString("val", size);
            writer.WriteEndElement();
            writer.WriteStartElement("name", SpreadsheetNamespace);
            writer.WriteAttributeString("val", name);
            writer.WriteEndElement();
            writer.WriteStartElement("family", SpreadsheetNamespace);
            writer.WriteAttributeString("val", "2");
            writer.WriteEndElement();
            writer.WriteStartElement("scheme", SpreadsheetNamespace);
            writer.WriteAttributeString("val", "minor");
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WritePatternFill(
            XmlWriter writer,
            string patternType,
            string foregroundRgb)
        {
            writer.WriteStartElement("fill", SpreadsheetNamespace);
            writer.WriteStartElement("patternFill", SpreadsheetNamespace);
            writer.WriteAttributeString("patternType", patternType);
            if (!String.IsNullOrEmpty(foregroundRgb))
            {
                writer.WriteStartElement("fgColor", SpreadsheetNamespace);
                writer.WriteAttributeString("rgb", foregroundRgb);
                writer.WriteEndElement();
                writer.WriteStartElement("bgColor", SpreadsheetNamespace);
                writer.WriteAttributeString("indexed", "64");
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static void WriteBorder(XmlWriter writer, bool thin)
        {
            writer.WriteStartElement("border", SpreadsheetNamespace);
            WriteBorderSide(writer, "left", thin);
            WriteBorderSide(writer, "right", thin);
            WriteBorderSide(writer, "top", thin);
            WriteBorderSide(writer, "bottom", thin);
            writer.WriteElementString("diagonal", SpreadsheetNamespace, String.Empty);
            writer.WriteEndElement();
        }

        private static void WriteBorderSide(XmlWriter writer, string name, bool thin)
        {
            writer.WriteStartElement(name, SpreadsheetNamespace);
            if (thin)
            {
                writer.WriteAttributeString("style", "thin");
                writer.WriteStartElement("color", SpreadsheetNamespace);
                writer.WriteAttributeString("rgb", "FFD9E2F3");
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }

        private static void WriteXf(
            XmlWriter writer,
            int numberFormatId,
            int fontId,
            int fillId,
            int borderId,
            bool centered,
            bool wrapped)
        {
            writer.WriteStartElement("xf", SpreadsheetNamespace);
            writer.WriteAttributeString(
                "numFmtId",
                numberFormatId.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("fontId", fontId.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("fillId", fillId.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString(
                "borderId",
                borderId.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("xfId", "0");
            if (numberFormatId != 0)
            {
                writer.WriteAttributeString("applyNumberFormat", "1");
            }
            if (fontId != 0)
            {
                writer.WriteAttributeString("applyFont", "1");
            }
            if (fillId != 0)
            {
                writer.WriteAttributeString("applyFill", "1");
            }
            if (borderId != 0)
            {
                writer.WriteAttributeString("applyBorder", "1");
            }
            if (centered || wrapped)
            {
                writer.WriteAttributeString("applyAlignment", "1");
                writer.WriteStartElement("alignment", SpreadsheetNamespace);
                if (centered)
                {
                    writer.WriteAttributeString("horizontal", "center");
                    writer.WriteAttributeString("vertical", "center");
                }
                if (wrapped)
                {
                    writer.WriteAttributeString("wrapText", "1");
                }
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }

        private static void WriteWorksheet(PackagePart sheetPart, DataTable table)
        {
            int columnCount = Math.Max(1, table.Columns.Count);
            int lastRow = Math.Max(1, table.Rows.Count + 1);
            string lastColumn = GetColumnName(columnCount);
            string usedRange = "A1:" + lastColumn +
                lastRow.ToString(CultureInfo.InvariantCulture);

            using (Stream stream = sheetPart.GetStream(FileMode.Create, FileAccess.Write))
            using (XmlWriter writer = CreateXmlWriter(stream))
            {
                writer.WriteStartDocument(true);
                writer.WriteStartElement("worksheet", SpreadsheetNamespace);
                writer.WriteAttributeString("xmlns", "r", null, RelationshipNamespace);

                writer.WriteStartElement("dimension", SpreadsheetNamespace);
                writer.WriteAttributeString("ref", usedRange);
                writer.WriteEndElement();

                writer.WriteStartElement("sheetViews", SpreadsheetNamespace);
                writer.WriteStartElement("sheetView", SpreadsheetNamespace);
                writer.WriteAttributeString("workbookViewId", "0");
                writer.WriteAttributeString("showGridLines", "1");
                writer.WriteStartElement("pane", SpreadsheetNamespace);
                writer.WriteAttributeString("ySplit", "1");
                writer.WriteAttributeString("topLeftCell", "A2");
                writer.WriteAttributeString("activePane", "bottomLeft");
                writer.WriteAttributeString("state", "frozen");
                writer.WriteEndElement();
                writer.WriteStartElement("selection", SpreadsheetNamespace);
                writer.WriteAttributeString("pane", "bottomLeft");
                writer.WriteAttributeString("activeCell", "A2");
                writer.WriteAttributeString("sqref", "A2");
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.WriteEndElement();

                writer.WriteStartElement("sheetFormatPr", SpreadsheetNamespace);
                writer.WriteAttributeString("defaultRowHeight", "18");
                writer.WriteEndElement();

                WriteColumns(writer, table);

                writer.WriteStartElement("sheetData", SpreadsheetNamespace);
                WriteHeaderRow(writer, table);
                for (int rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
                {
                    WriteDataRow(writer, table, rowIndex);
                }
                writer.WriteEndElement();

                writer.WriteStartElement("autoFilter", SpreadsheetNamespace);
                writer.WriteAttributeString("ref", usedRange);
                writer.WriteEndElement();

                writer.WriteStartElement("pageMargins", SpreadsheetNamespace);
                writer.WriteAttributeString("left", "0.3");
                writer.WriteAttributeString("right", "0.3");
                writer.WriteAttributeString("top", "0.5");
                writer.WriteAttributeString("bottom", "0.5");
                writer.WriteAttributeString("header", "0.2");
                writer.WriteAttributeString("footer", "0.2");
                writer.WriteEndElement();

                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
        }

        private static void WriteColumns(XmlWriter writer, DataTable table)
        {
            writer.WriteStartElement("cols", SpreadsheetNamespace);
            int count = Math.Max(1, table.Columns.Count);
            for (int index = 0; index < count; index++)
            {
                double width = table.Columns.Count == 0
                    ? 20.0
                    : CalculateColumnWidth(table, index);
                writer.WriteStartElement("col", SpreadsheetNamespace);
                writer.WriteAttributeString(
                    "min",
                    (index + 1).ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString(
                    "max",
                    (index + 1).ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString(
                    "width",
                    width.ToString("0.0", CultureInfo.InvariantCulture));
                writer.WriteAttributeString("customWidth", "1");
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }

        private static double CalculateColumnWidth(DataTable table, int columnIndex)
        {
            string caption = GetColumnCaption(table.Columns[columnIndex]);
            int maximum = DisplayLength(caption);
            int sampleCount = Math.Min(table.Rows.Count, 200);
            for (int rowIndex = 0; rowIndex < sampleCount; rowIndex++)
            {
                object value = table.Rows[rowIndex][columnIndex];
                string text = value == null || value == DBNull.Value
                    ? String.Empty
                    : Convert.ToString(value, CultureInfo.CurrentCulture);
                maximum = Math.Max(maximum, DisplayLength(text));
            }

            double maximumWidth = IsWrappedColumn(table.Columns[columnIndex])
                ? 58.0
                : 42.0;
            double width = Math.Max(10.0, Math.Min(maximumWidth, maximum + 3.0));
            if (IsPercentageColumn(table.Columns[columnIndex]))
            {
                width = Math.Max(12.0, width);
            }
            if (IsWrappedColumn(table.Columns[columnIndex]))
            {
                width = Math.Max(48.0, width);
            }
            return width;
        }

        private static int DisplayLength(string value)
        {
            if (String.IsNullOrEmpty(value))
            {
                return 0;
            }

            int length = 0;
            for (int index = 0; index < value.Length; index++)
            {
                length += value[index] > 255 ? 2 : 1;
            }
            return length;
        }

        private static void WriteHeaderRow(XmlWriter writer, DataTable table)
        {
            writer.WriteStartElement("row", SpreadsheetNamespace);
            writer.WriteAttributeString("r", "1");
            writer.WriteAttributeString("ht", "24");
            writer.WriteAttributeString("customHeight", "1");

            if (table.Columns.Count == 0)
            {
                WriteInlineStringCell(writer, "A1", "内容", 1);
            }
            else
            {
                for (int index = 0; index < table.Columns.Count; index++)
                {
                    WriteInlineStringCell(
                        writer,
                        GetColumnName(index + 1) + "1",
                        GetColumnCaption(table.Columns[index]),
                        1);
                }
            }
            writer.WriteEndElement();
        }

        private static string GetColumnCaption(DataColumn column)
        {
            return String.IsNullOrWhiteSpace(column.Caption)
                ? column.ColumnName
                : column.Caption;
        }

        private static void WriteDataRow(XmlWriter writer, DataTable table, int rowIndex)
        {
            int excelRow = rowIndex + 2;
            writer.WriteStartElement("row", SpreadsheetNamespace);
            writer.WriteAttributeString(
                "r",
                excelRow.ToString(CultureInfo.InvariantCulture));
            int wrappedHeight = CalculateWrappedRowHeight(table, rowIndex);
            if (wrappedHeight > 18)
            {
                writer.WriteAttributeString(
                    "ht",
                    wrappedHeight.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("customHeight", "1");
            }

            for (int columnIndex = 0;
                columnIndex < table.Columns.Count;
                columnIndex++)
            {
                object value = table.Rows[rowIndex][columnIndex];
                if (value == null || value == DBNull.Value)
                {
                    continue;
                }

                string cellReference = GetColumnName(columnIndex + 1) +
                    excelRow.ToString(CultureInfo.InvariantCulture);
                bool percentage = IsPercentageColumn(table.Columns[columnIndex]);
                double numeric;
                if (percentage && TryGetRate(value, out numeric))
                {
                    WriteNumberCell(writer, cellReference, numeric, 2);
                }
                else if (TryGetNumber(value, out numeric))
                {
                    WriteNumberCell(writer, cellReference, numeric, 3);
                }
                else
                {
                    int styleIndex = IsWrappedColumn(table.Columns[columnIndex])
                        ? 4
                        : 3;
                    WriteInlineStringCell(
                        writer,
                        cellReference,
                        Convert.ToString(value, CultureInfo.CurrentCulture),
                        styleIndex);
                }
            }
            writer.WriteEndElement();
        }

        private static int CalculateWrappedRowHeight(
            DataTable table,
            int rowIndex)
        {
            int maximumLines = 1;
            for (int columnIndex = 0;
                columnIndex < table.Columns.Count;
                columnIndex++)
            {
                DataColumn column = table.Columns[columnIndex];
                if (!IsWrappedColumn(column))
                {
                    continue;
                }

                object value = table.Rows[rowIndex][columnIndex];
                string text = value == null || value == DBNull.Value
                    ? String.Empty
                    : Convert.ToString(value, CultureInfo.CurrentCulture);
                int displayLength = DisplayLength(text);
                int lines = Math.Max(1, (displayLength + 51) / 52);
                maximumLines = Math.Max(maximumLines, lines);
            }
            return Math.Min(90, maximumLines * 18);
        }

        private static bool IsWrappedColumn(DataColumn column)
        {
            object explicitWrap = column.ExtendedProperties["Wrap"];
            return explicitWrap != null &&
                Convert.ToBoolean(explicitWrap, CultureInfo.InvariantCulture);
        }

        private static bool IsPercentageColumn(DataColumn column)
        {
            object explicitFormat = column.ExtendedProperties["Format"];
            if (explicitFormat != null &&
                String.Equals(
                    Convert.ToString(explicitFormat, CultureInfo.InvariantCulture),
                    "Percentage",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string name = GetColumnCaption(column);
            return name.IndexOf("率", StringComparison.Ordinal) >= 0 ||
                name.IndexOf("置信度", StringComparison.Ordinal) >= 0 ||
                name.IndexOf("rate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("percent", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("accuracy", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void WriteInlineStringCell(
            XmlWriter writer,
            string reference,
            string value,
            int styleIndex)
        {
            writer.WriteStartElement("c", SpreadsheetNamespace);
            writer.WriteAttributeString("r", reference);
            writer.WriteAttributeString(
                "s",
                styleIndex.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("t", "inlineStr");
            writer.WriteStartElement("is", SpreadsheetNamespace);
            writer.WriteStartElement("t", SpreadsheetNamespace);
            if (!String.IsNullOrEmpty(value) &&
                (Char.IsWhiteSpace(value[0]) ||
                 Char.IsWhiteSpace(value[value.Length - 1])))
            {
                writer.WriteAttributeString(
                    "xml",
                    "space",
                    "http://www.w3.org/XML/1998/namespace",
                    "preserve");
            }
            writer.WriteString(SanitizeXmlText(value));
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static string SanitizeXmlText(string value)
        {
            if (String.IsNullOrEmpty(value))
            {
                return String.Empty;
            }

            var builder = new StringBuilder(value.Length);
            for (int index = 0; index < value.Length; index++)
            {
                char character = value[index];
                if (XmlConvert.IsXmlChar(character))
                {
                    builder.Append(character);
                }
            }
            return builder.ToString();
        }

        private static void WriteNumberCell(
            XmlWriter writer,
            string reference,
            double value,
            int styleIndex)
        {
            if (Double.IsNaN(value) || Double.IsInfinity(value))
            {
                WriteInlineStringCell(writer, reference, String.Empty, styleIndex);
                return;
            }

            writer.WriteStartElement("c", SpreadsheetNamespace);
            writer.WriteAttributeString("r", reference);
            writer.WriteAttributeString(
                "s",
                styleIndex.ToString(CultureInfo.InvariantCulture));
            writer.WriteStartElement("v", SpreadsheetNamespace);
            writer.WriteString(value.ToString("R", CultureInfo.InvariantCulture));
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        private static string GetColumnName(int oneBasedColumn)
        {
            var builder = new StringBuilder();
            int value = oneBasedColumn;
            while (value > 0)
            {
                value--;
                builder.Insert(0, (char)('A' + value % 26));
                value /= 26;
            }
            return builder.ToString();
        }

        private static bool TryGetNumber(object value, out double number)
        {
            if (value is Byte || value is SByte ||
                value is Int16 || value is UInt16 ||
                value is Int32 || value is UInt32 ||
                value is Int64 || value is UInt64 ||
                value is Single || value is Double ||
                value is Decimal)
            {
                number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                return true;
            }

            number = 0.0;
            return false;
        }

        private static bool TryGetRate(object value, out double rate)
        {
            string text = value as string;
            if (text != null)
            {
                text = text.Trim();
                bool hasPercent = text.EndsWith("%", StringComparison.Ordinal);
                if (hasPercent)
                {
                    text = text.Substring(0, text.Length - 1).Trim();
                }

                double parsed;
                if (Double.TryParse(
                    text,
                    NumberStyles.Float,
                    CultureInfo.CurrentCulture,
                    out parsed) ||
                    Double.TryParse(
                        text,
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out parsed))
                {
                    rate = hasPercent || Math.Abs(parsed) > 1.0
                        ? parsed / 100.0
                        : parsed;
                    return true;
                }
            }

            if (TryGetNumber(value, out rate))
            {
                if (Math.Abs(rate) > 1.0 && Math.Abs(rate) <= 100.0)
                {
                    rate /= 100.0;
                }
                return true;
            }

            rate = 0.0;
            return false;
        }

        private static IEnumerable GetCollection(object source, params string[] names)
        {
            object value = ReadMember(source, names);
            if (value == null || value is string)
            {
                return null;
            }
            return value as IEnumerable;
        }

        private static object ReadMember(object source, params string[] names)
        {
            if (source == null)
            {
                return null;
            }

            DataRow dataRow = source as DataRow;
            if (dataRow != null)
            {
                for (int index = 0; index < names.Length; index++)
                {
                    if (dataRow.Table.Columns.Contains(names[index]))
                    {
                        object value = dataRow[names[index]];
                        return value == DBNull.Value ? null : value;
                    }
                }
            }

            IDictionary dictionary = source as IDictionary;
            if (dictionary != null)
            {
                foreach (DictionaryEntry item in dictionary)
                {
                    string key = item.Key as string;
                    if (key == null)
                    {
                        continue;
                    }
                    for (int index = 0; index < names.Length; index++)
                    {
                        if (String.Equals(
                            key,
                            names[index],
                            StringComparison.OrdinalIgnoreCase))
                        {
                            return item.Value;
                        }
                    }
                }
            }

            Type type = source.GetType();
            const BindingFlags flags =
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;
            for (int index = 0; index < names.Length; index++)
            {
                PropertyInfo property = type.GetProperty(names[index], flags);
                if (property != null && property.GetIndexParameters().Length == 0)
                {
                    return property.GetValue(source, null);
                }

                FieldInfo field = type.GetField(names[index], flags);
                if (field != null)
                {
                    return field.GetValue(source);
                }
            }
            return null;
        }

        private static string ReadText(object source, params string[] names)
        {
            object value = ReadMember(source, names);
            return value == null
                ? String.Empty
                : Convert.ToString(value, CultureInfo.CurrentCulture);
        }

        private static int? ReadInteger(object source, params string[] names)
        {
            object value = ReadMember(source, names);
            if (value == null)
            {
                return null;
            }

            try
            {
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            catch (FormatException)
            {
                return null;
            }
            catch (InvalidCastException)
            {
                return null;
            }
            catch (OverflowException)
            {
                return null;
            }
        }

        private static double? ReadRate(object source, params string[] names)
        {
            object value = ReadMember(source, names);
            double result;
            return value != null && TryGetRate(value, out result)
                ? (double?)result
                : null;
        }

        private static bool? ReadBoolean(object source, params string[] names)
        {
            object value = ReadMember(source, names);
            if (value == null)
            {
                return null;
            }

            if (value is bool)
            {
                return (bool)value;
            }

            bool parsed;
            if (Boolean.TryParse(
                Convert.ToString(value, CultureInfo.InvariantCulture),
                out parsed))
            {
                return parsed;
            }
            return null;
        }

        private static DataTable CreateQuestionTable(IEnumerable source)
        {
            DataTable table = CreateEmptyQuestionTable();
            if (source == null)
            {
                return table;
            }

            int ordinal = 0;
            foreach (object item in source)
            {
                ordinal++;
                string question = ReadText(
                    item,
                    "DisplayName", "QuestionNumber", "QuestionNo",
                    "QuestionIndex", "QuestionId",
                    "QuestionLabel", "Label", "Number", "Index", "Title", "题号");
                if (String.IsNullOrWhiteSpace(question))
                {
                    question = ordinal.ToString(CultureInfo.InvariantCulture);
                }

                int correct = ReadInteger(
                    item,
                    "CorrectCount", "Correct", "RightCount", "CorrectStudents",
                    "SuccessCount", "正确人数", "正确题数") ?? 0;
                int incorrect = ReadInteger(
                    item,
                    "IncorrectCount", "ErrorCount", "WrongCount", "Incorrect",
                    "Errors", "IncorrectStudents", "错误人数", "错误题数") ?? 0;
                int total = ReadInteger(
                    item,
                    "TotalStudents", "TotalCount", "StudentCount", "Total", "总人数") ??
                    Math.Max(0, correct + incorrect);
                double? correctRate = ReadRate(
                    item,
                    "CorrectRate", "Accuracy", "RightRate", "正确率");
                double? errorRate = ReadRate(
                    item,
                    "IncorrectRate", "ErrorRate", "WrongRate", "错误率");

                if (!correctRate.HasValue)
                {
                    correctRate = total == 0 ? 0.0 : (double)correct / total;
                }
                if (!errorRate.HasValue)
                {
                    errorRate = total == 0 ? 0.0 : (double)incorrect / total;
                }

                table.Rows.Add(
                    FormatQuestionLabel(question),
                    correct,
                    incorrect,
                    correctRate.Value,
                    errorRate.Value);
            }
            return table;
        }

        private static DataTable CreateStudentTable(IEnumerable source)
        {
            DataTable table = CreateEmptyStudentTable();
            if (source == null)
            {
                return table;
            }

            int ordinal = 0;
            foreach (object item in source)
            {
                ordinal++;
                string student = ReadText(
                    item,
                    "StudentName", "Name", "DisplayName", "StudentId",
                    "FileName", "SourceName", "学生", "姓名");
                if (String.IsNullOrWhiteSpace(student))
                {
                    student = "学生" + ordinal.ToString(CultureInfo.InvariantCulture);
                }

                int correct = ReadInteger(
                    item,
                    "CorrectCount", "Correct", "RightCount", "正确题数") ?? 0;
                int incorrect = ReadInteger(
                    item,
                    "IncorrectCount", "ErrorCount", "WrongCount", "错误题数") ?? 0;
                int total = ReadInteger(
                    item,
                    "TotalQuestions", "TotalCount", "QuestionCount", "Total", "总题数") ??
                    Math.Max(0, correct + incorrect);
                double? correctRate = ReadRate(
                    item,
                    "CorrectRate", "Accuracy", "RightRate", "正确率");
                double? errorRate = ReadRate(
                    item,
                    "IncorrectRate", "ErrorRate", "WrongRate", "错误率");
                if (!correctRate.HasValue)
                {
                    correctRate = total == 0 ? 0.0 : (double)correct / total;
                }
                if (!errorRate.HasValue)
                {
                    errorRate = total == 0 ? 0.0 : (double)incorrect / total;
                }

                table.Rows.Add(
                    student,
                    correct,
                    incorrect,
                    total,
                    correctRate.Value,
                    errorRate.Value);
            }
            return table;
        }

        private static DataTable CreateTopErrorTable(IEnumerable source)
        {
            DataTable table = CreateEmptyTopErrorTable();
            if (source == null)
            {
                return table;
            }

            int rank = 0;
            foreach (object item in source)
            {
                if (rank >= 10)
                {
                    break;
                }

                rank++;
                string question = ReadText(
                    item,
                    "DisplayName", "QuestionNumber", "QuestionNo",
                    "QuestionIndex", "QuestionId",
                    "QuestionLabel", "Label", "Number", "Index", "Title", "题号");
                if (String.IsNullOrWhiteSpace(question))
                {
                    question = rank.ToString(CultureInfo.InvariantCulture);
                }
                int incorrect = ReadInteger(
                    item,
                    "IncorrectCount", "ErrorCount", "WrongCount", "Incorrect",
                    "Errors", "IncorrectStudents", "错误人数", "错误题数") ?? 0;
                double errorRate = ReadRate(
                    item,
                    "IncorrectRate", "ErrorRate", "WrongRate", "错误率") ?? 0.0;
                table.Rows.Add(
                    rank,
                    FormatQuestionLabel(question),
                    incorrect,
                    errorRate);
            }
            return table;
        }

        private static DataTable CreateTopErrorTableFromQuestions(DataTable questions)
        {
            DataTable table = CreateEmptyTopErrorTable();
            var rows = new List<DataRow>();
            foreach (DataRow row in questions.Rows)
            {
                rows.Add(row);
            }
            rows.Sort(delegate(DataRow left, DataRow right)
            {
                double leftRate = Convert.ToDouble(left["错误率"], CultureInfo.InvariantCulture);
                double rightRate = Convert.ToDouble(right["错误率"], CultureInfo.InvariantCulture);
                int compare = rightRate.CompareTo(leftRate);
                if (compare != 0)
                {
                    return compare;
                }
                return StringComparer.CurrentCulture.Compare(
                    Convert.ToString(left["题号"], CultureInfo.CurrentCulture),
                    Convert.ToString(right["题号"], CultureInfo.CurrentCulture));
            });

            int count = Math.Min(10, rows.Count);
            for (int index = 0; index < count; index++)
            {
                table.Rows.Add(
                    index + 1,
                    rows[index]["题号"],
                    rows[index]["错误人数"],
                    rows[index]["错误率"]);
            }
            return table;
        }

        private static DataTable CreateAnomalyTable(IEnumerable source)
        {
            DataTable table = CreateEmptyAnomalyTable();
            if (source == null)
            {
                return table;
            }

            int ordinal = 0;
            foreach (object item in source)
            {
                ordinal++;
                string studentOrFile = ReadText(
                    item,
                    "StudentName", "Name", "DisplayName", "FileName",
                    "SourcePath", "SourceName", "学生", "文件");
                string question = ReadText(
                    item,
                    "QuestionNumber", "QuestionNo", "QuestionIndex", "QuestionId",
                    "QuestionLabel", "Label", "Number", "Index", "题号");
                string reason = ReadText(
                    item,
                    "Reason", "Message", "Description", "Details",
                    "Error", "异常说明", "原因");
                string kind = ReadText(
                    item,
                    "Kind", "AnomalyKind", "Type", "异常类型");
                double? confidence = ReadRate(
                    item,
                    "Confidence", "ConfidenceScore", "Score", "置信度");
                bool? requiresReview = ReadBoolean(
                    item,
                    "RequiresReview", "NeedsReview", "需复核");

                table.Rows.Add(
                    ordinal,
                    studentOrFile,
                    String.IsNullOrWhiteSpace(question)
                        ? String.Empty
                        : FormatQuestionLabel(question),
                    kind,
                    reason,
                    confidence.HasValue ? (object)confidence.Value : DBNull.Value,
                    requiresReview.HasValue
                        ? (requiresReview.Value ? "是" : "否")
                        : String.Empty);
            }
            return table;
        }

        private static string FormatQuestionLabel(string value)
        {
            string text = value == null ? String.Empty : value.Trim();
            if (text.Length == 0 ||
                text.StartsWith("第", StringComparison.Ordinal) ||
                text.EndsWith("题", StringComparison.Ordinal))
            {
                return text;
            }

            int number;
            return Int32.TryParse(
                text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out number)
                ? "第" + number.ToString(CultureInfo.InvariantCulture) + "题"
                : text;
        }

        private static DataTable CreateEmptyQuestionTable()
        {
            var table = new DataTable("每题统计");
            table.Locale = CultureInfo.InvariantCulture;
            table.Columns.Add("题号", typeof(string));
            table.Columns.Add("正确人数", typeof(int));
            table.Columns.Add("错误人数", typeof(int));
            AddPercentageColumn(table, "正确率");
            AddPercentageColumn(table, "错误率");
            return table;
        }

        private static DataTable CreateEmptyStudentTable()
        {
            var table = new DataTable("学生统计");
            table.Locale = CultureInfo.InvariantCulture;
            table.Columns.Add("学生", typeof(string));
            table.Columns.Add("正确题数", typeof(int));
            table.Columns.Add("错误题数", typeof(int));
            table.Columns.Add("总题数", typeof(int));
            AddPercentageColumn(table, "正确率");
            AddPercentageColumn(table, "错误率");
            return table;
        }

        private static DataTable CreateEmptyTopErrorTable()
        {
            var table = new DataTable("错误率排序");
            table.Locale = CultureInfo.InvariantCulture;
            table.Columns.Add("排名", typeof(int));
            table.Columns.Add("题号", typeof(string));
            table.Columns.Add("错误人数", typeof(int));
            AddPercentageColumn(table, "错误率");
            return table;
        }

        private static DataTable CreateEmptyAnomalyTable()
        {
            var table = new DataTable("识别异常");
            table.Locale = CultureInfo.InvariantCulture;
            table.Columns.Add("序号", typeof(int));
            table.Columns.Add("学生/文件", typeof(string));
            table.Columns.Add("题号", typeof(string));
            table.Columns.Add("异常类型", typeof(string));
            DataColumn messageColumn =
                table.Columns.Add("异常说明", typeof(string));
            messageColumn.ExtendedProperties["Wrap"] = true;
            AddPercentageColumn(table, "置信度");
            table.Columns.Add("需复核", typeof(string));
            return table;
        }

        private static void AddPercentageColumn(DataTable table, string name)
        {
            DataColumn column = table.Columns.Add(name, typeof(double));
            column.ExtendedProperties["Format"] = "Percentage";
        }
    }

    /// <summary>
    /// Stable DataTable-based boundary for callers that do not want reflection.
    /// </summary>
    public sealed class XlsxWorkbookData
    {
        public DataTable QuestionStatistics { get; set; }
        public DataTable StudentStatistics { get; set; }
        public DataTable ErrorRanking { get; set; }
        public DataTable RecognitionAnomalies { get; set; }
    }
}
