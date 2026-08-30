package com.exercisemark.mobile.export;

import com.exercisemark.mobile.model.Project;

import java.io.IOException;
import java.io.OutputStream;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.List;
import java.util.Locale;
import java.util.TimeZone;
import java.util.zip.ZipEntry;
import java.util.zip.ZipOutputStream;

/** Dependency-free Office Open XML writer. */
public final class XlsxExporter {
    public static final String MIME = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private XlsxExporter() { }

    public static void write(Project project, OutputStream output) throws IOException {
        try (ZipOutputStream zip = new ZipOutputStream(output)) {
            put(zip, "[Content_Types].xml", contentTypes());
            put(zip, "_rels/.rels", rootRelationships());
            put(zip, "docProps/core.xml", coreProperties());
            put(zip, "docProps/app.xml", appProperties());
            put(zip, "xl/workbook.xml", workbook());
            put(zip, "xl/_rels/workbook.xml.rels", workbookRelationships());
            put(zip, "xl/styles.xml", styles());
            put(zip, "xl/worksheets/sheet1.xml", questionSheet(project));
            put(zip, "xl/worksheets/sheet2.xml", studentSheet(project));
            put(zip, "xl/worksheets/sheet3.xml", topSheet(project));
            put(zip, "xl/worksheets/sheet4.xml", anomalySheet(project));
        }
    }

    private static String questionSheet(Project project) {
        Sheet sheet = new Sheet(new double[]{18, 13, 13, 13, 13, 13, 13});
        sheet.header("题号", "正确人数", "错误人数", "有效人数", "正确率", "错误率", "待复核");
        for (Project.QuestionStat stat : project.questionStats()) {
            sheet.beginRow();
            sheet.text(stat.label);
            sheet.number(stat.correct);
            sheet.number(stat.wrong);
            sheet.number(stat.total);
            sheet.percent(stat.total == 0 ? 0 : stat.correct / (double) stat.total);
            sheet.percent(stat.total == 0 ? 0 : stat.wrong / (double) stat.total);
            sheet.number(stat.review);
            sheet.endRow();
        }
        return sheet.finish();
    }

    private static String studentSheet(Project project) {
        Sheet sheet = new Sheet(new double[]{24, 13, 13, 13, 13, 13});
        sheet.header("学生", "正确题数", "错误题数", "有效题数", "正确率", "待复核");
        for (Project.StudentStat stat : project.studentStats()) {
            sheet.beginRow();
            sheet.text(stat.name);
            sheet.number(stat.correct);
            sheet.number(stat.wrong);
            sheet.number(stat.total);
            sheet.percent(stat.total == 0 ? 0 : stat.correct / (double) stat.total);
            sheet.number(stat.review);
            sheet.endRow();
        }
        return sheet.finish();
    }

    private static String topSheet(Project project) {
        Sheet sheet = new Sheet(new double[]{10, 18, 13, 13, 13});
        sheet.header("排名", "题号", "错误人数", "有效人数", "错误率");
        List<Project.QuestionStat> stats = project.errorTop10();
        for (int i = 0; i < stats.size(); i++) {
            Project.QuestionStat stat = stats.get(i);
            sheet.beginRow();
            sheet.number(i + 1);
            sheet.text(stat.label);
            sheet.number(stat.wrong);
            sheet.number(stat.total);
            sheet.percent(stat.total == 0 ? 0 : stat.wrong / (double) stat.total);
            sheet.endRow();
        }
        return sheet.finish();
    }

    private static String anomalySheet(Project project) {
        Sheet sheet = new Sheet(new double[]{24, 18, 58});
        sheet.header("学生", "题号", "异常/低置信原因");
        List<Project.Anomaly> anomalies = project.anomalies();
        if (anomalies.isEmpty()) {
            sheet.beginRow();
            sheet.text("—");
            sheet.text("—");
            sheet.text("没有待复核异常记录");
            sheet.endRow();
        } else {
            for (Project.Anomaly anomaly : anomalies) {
                sheet.beginRow();
                sheet.text(anomaly.student);
                sheet.text(anomaly.question);
                sheet.text(anomaly.reason);
                sheet.endRow();
            }
        }
        return sheet.finish();
    }

    private static void put(ZipOutputStream zip, String path, String text) throws IOException {
        zip.putNextEntry(new ZipEntry(path));
        byte[] bytes = text.getBytes("UTF-8");
        zip.write(bytes);
        zip.closeEntry();
    }

    private static String contentTypes() {
        return xmlHeader()
                + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>"
                + "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>"
                + "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                + "<Override PartName=\"/xl/worksheets/sheet2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                + "<Override PartName=\"/xl/worksheets/sheet3.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                + "<Override PartName=\"/xl/worksheets/sheet4.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                + "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>"
                + "<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>"
                + "</Types>";
    }

    private static String rootRelationships() {
        return xmlHeader()
                + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>"
                + "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>"
                + "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties\" Target=\"docProps/app.xml\"/>"
                + "</Relationships>";
    }

    private static String workbook() {
        return xmlHeader()
                + "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">"
                + "<bookViews><workbookView/></bookViews><sheets>"
                + "<sheet name=\"每题统计\" sheetId=\"1\" r:id=\"rId1\"/>"
                + "<sheet name=\"学生统计\" sheetId=\"2\" r:id=\"rId2\"/>"
                + "<sheet name=\"错误率排序\" sheetId=\"3\" r:id=\"rId3\"/>"
                + "<sheet name=\"识别异常\" sheetId=\"4\" r:id=\"rId4\"/>"
                + "</sheets><calcPr calcId=\"0\"/></workbook>";
    }

    private static String workbookRelationships() {
        return xmlHeader()
                + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>"
                + "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet2.xml\"/>"
                + "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet3.xml\"/>"
                + "<Relationship Id=\"rId4\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet4.xml\"/>"
                + "<Relationship Id=\"rId5\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>"
                + "</Relationships>";
    }

    private static String styles() {
        return xmlHeader()
                + "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
                + "<numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"0.0%\"/></numFmts>"
                + "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Microsoft YaHei\"/></font>"
                + "<font><b/><color rgb=\"FFFFFFFF\"/><sz val=\"11\"/><name val=\"Microsoft YaHei\"/></font></fonts>"
                + "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>"
                + "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF2457E6\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>"
                + "<borders count=\"2\"><border/><border><left style=\"thin\"><color rgb=\"FFD9DEE9\"/></left><right style=\"thin\"><color rgb=\"FFD9DEE9\"/></right><top style=\"thin\"><color rgb=\"FFD9DEE9\"/></top><bottom style=\"thin\"><color rgb=\"FFD9DEE9\"/></bottom></border></borders>"
                + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
                + "<cellXfs count=\"3\">"
                + "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\"><alignment vertical=\"center\"/></xf>"
                + "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\"><alignment vertical=\"center\"/></xf>"
                + "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>"
                + "</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>"
                + "</styleSheet>";
    }

    private static String coreProperties() {
        String date = isoDate();
        return xmlHeader()
                + "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">"
                + "<dc:title>练习批改统计</dc:title><dc:creator>练习批改统计 Android 版</dc:creator>"
                + "<dcterms:created xsi:type=\"dcterms:W3CDTF\">" + date + "</dcterms:created>"
                + "<dcterms:modified xsi:type=\"dcterms:W3CDTF\">" + date + "</dcterms:modified></cp:coreProperties>";
    }

    private static String appProperties() {
        return xmlHeader()
                + "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\" xmlns:vt=\"http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes\">"
                + "<Application>练习批改统计 Android 版</Application><DocSecurity>0</DocSecurity><ScaleCrop>false</ScaleCrop>"
                + "<HeadingPairs><vt:vector size=\"2\" baseType=\"variant\"><vt:variant><vt:lpstr>工作表</vt:lpstr></vt:variant><vt:variant><vt:i4>4</vt:i4></vt:variant></vt:vector></HeadingPairs>"
                + "<TitlesOfParts><vt:vector size=\"4\" baseType=\"lpstr\"><vt:lpstr>每题统计</vt:lpstr><vt:lpstr>学生统计</vt:lpstr><vt:lpstr>错误率排序</vt:lpstr><vt:lpstr>识别异常</vt:lpstr></vt:vector></TitlesOfParts>"
                + "</Properties>";
    }

    private static String isoDate() {
        SimpleDateFormat format = new SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss'Z'", Locale.US);
        format.setTimeZone(TimeZone.getTimeZone("UTC"));
        return format.format(new Date());
    }

    private static String xmlHeader() {
        return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
    }

    private static String escape(String value) {
        if (value == null) return "";
        return value.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
                .replace("\"", "&quot;").replace("'", "&apos;");
    }

    private static String columnName(int index) {
        StringBuilder value = new StringBuilder();
        int number = index + 1;
        while (number > 0) {
            int remainder = (number - 1) % 26;
            value.insert(0, (char) ('A' + remainder));
            number = (number - 1) / 26;
        }
        return value.toString();
    }

    private static final class Sheet {
        final StringBuilder rows = new StringBuilder();
        final double[] widths;
        int row;
        int column;
        int maximumColumn;

        Sheet(double[] widths) { this.widths = widths; }

        void header(String... values) {
            beginRow();
            for (String value : values) text(value, 2);
            endRow();
        }

        void beginRow() {
            row++;
            column = 0;
            rows.append("<row r=\"").append(row).append("\" ht=\"").append(row == 1 ? 24 : 21).append("\" customHeight=\"1\">");
        }

        void endRow() {
            maximumColumn = Math.max(maximumColumn, column);
            rows.append("</row>");
        }

        void text(String value) { text(value, 0); }

        void text(String value, int style) {
            String ref = columnName(column++) + row;
            rows.append("<c r=\"").append(ref).append("\" t=\"inlineStr\" s=\"").append(style).append("\"><is><t xml:space=\"preserve\">")
                    .append(escape(value)).append("</t></is></c>");
        }

        void number(double value) {
            String ref = columnName(column++) + row;
            rows.append("<c r=\"").append(ref).append("\" s=\"0\"><v>").append(value).append("</v></c>");
        }

        void percent(double value) {
            String ref = columnName(column++) + row;
            rows.append("<c r=\"").append(ref).append("\" s=\"1\"><v>").append(value).append("</v></c>");
        }

        String finish() {
            StringBuilder columns = new StringBuilder("<cols>");
            for (int i = 0; i < widths.length; i++) {
                columns.append("<col min=\"").append(i + 1).append("\" max=\"").append(i + 1)
                        .append("\" width=\"").append(widths[i]).append("\" customWidth=\"1\"/>");
            }
            columns.append("</cols>");
            String dimension = "A1:" + columnName(Math.max(0, maximumColumn - 1)) + Math.max(1, row);
            return xmlHeader()
                    + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
                    + "<dimension ref=\"" + dimension + "\"/><sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>"
                    + "<sheetFormatPr defaultRowHeight=\"21\"/>" + columns + "<sheetData>" + rows + "</sheetData>"
                    + "<autoFilter ref=\"" + dimension + "\"/><pageMargins left=\"0.4\" right=\"0.4\" top=\"0.6\" bottom=\"0.6\" header=\"0.2\" footer=\"0.2\"/>"
                    + "</worksheet>";
        }
    }
}
