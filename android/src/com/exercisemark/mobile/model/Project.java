package com.exercisemark.mobile.model;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.UUID;

/**
 * Current one-off grading batch.  The JSON contains only tiny metadata and decisions;
 * gallery images remain at their original document URIs and are never duplicated.
 */
public final class Project {
    public static final int SCHEMA_VERSION = 1;
    public static final int MAX_PAGES = 150;

    public String id = UUID.randomUUID().toString();
    public long createdAt = System.currentTimeMillis();
    public long updatedAt = createdAt;
    public boolean analyzed;
    public int referenceWidth;
    public int referenceHeight;
    public final ArrayList<PageItem> pages = new ArrayList<>();
    public final ArrayList<QuestionRegion> questions = new ArrayList<>();
    public final LinkedHashMap<String, Decision> decisions = new LinkedHashMap<>();

    public boolean isEmpty() {
        return pages.isEmpty();
    }

    public Decision getDecision(String pageId, String questionId) {
        return decisions.get(decisionKey(pageId, questionId));
    }

    public void putDecision(Decision decision) {
        decisions.put(decisionKey(decision.pageId, decision.questionId), decision);
        updatedAt = System.currentTimeMillis();
    }

    public static String decisionKey(String pageId, String questionId) {
        return pageId + "|" + questionId;
    }

    public void clearDecisions() {
        decisions.clear();
        analyzed = false;
        for (PageItem page : pages) {
            page.warning = "";
        }
    }

    public void replaceQuestions(List<QuestionRegion> value) {
        questions.clear();
        for (QuestionRegion source : value) {
            questions.add(source.copy());
        }
        sortAndRelabelQuestions();
        clearDecisions();
        updatedAt = System.currentTimeMillis();
    }

    public void sortAndRelabelQuestions() {
        Collections.sort(questions, new Comparator<QuestionRegion>() {
            @Override
            public int compare(QuestionRegion a, QuestionRegion b) {
                int columnCompare = Integer.compare(a.column, b.column);
                if (columnCompare != 0) return columnCompare;
                int topCompare = Float.compare(a.top, b.top);
                if (topCompare != 0) return topCompare;
                return Float.compare(a.left, b.left);
            }
        });
        for (int i = 0; i < questions.size(); i++) {
            QuestionRegion region = questions.get(i);
            if (region.id == null || region.id.trim().isEmpty()) {
                region.id = UUID.randomUUID().toString();
            }
            if (region.label == null || region.label.trim().isEmpty() || region.autoLabel) {
                region.label = "第" + (i + 1) + "题";
                region.autoLabel = true;
            }
            region.normalize();
        }
    }

    public List<QuestionStat> questionStats() {
        ArrayList<QuestionStat> stats = new ArrayList<>();
        for (QuestionRegion question : questions) {
            QuestionStat stat = new QuestionStat(question.id, question.label);
            for (PageItem page : pages) {
                Decision decision = getDecision(page.id, question.id);
                if (decision == null) continue;
                stat.total++;
                if (decision.correct) stat.correct++; else stat.wrong++;
                if (decision.review && !decision.manual) stat.review++;
            }
            stats.add(stat);
        }
        return stats;
    }

    public List<StudentStat> studentStats() {
        ArrayList<StudentStat> stats = new ArrayList<>();
        for (PageItem page : pages) {
            StudentStat stat = new StudentStat(page.id, page.studentName);
            for (QuestionRegion question : questions) {
                Decision decision = getDecision(page.id, question.id);
                if (decision == null) continue;
                stat.total++;
                if (decision.correct) stat.correct++; else stat.wrong++;
                if (decision.review && !decision.manual) stat.review++;
            }
            stats.add(stat);
        }
        return stats;
    }

    public List<QuestionStat> errorTop10() {
        ArrayList<QuestionStat> stats = new ArrayList<>(questionStats());
        Collections.sort(stats, new Comparator<QuestionStat>() {
            @Override
            public int compare(QuestionStat a, QuestionStat b) {
                int rate = Double.compare(b.wrongRate(), a.wrongRate());
                if (rate != 0) return rate;
                return Integer.compare(b.wrong, a.wrong);
            }
        });
        if (stats.size() > 10) {
            return new ArrayList<>(stats.subList(0, 10));
        }
        return stats;
    }

    public List<Anomaly> anomalies() {
        ArrayList<Anomaly> items = new ArrayList<>();
        for (PageItem page : pages) {
            if (page.warning != null && !page.warning.trim().isEmpty()) {
                items.add(new Anomaly(page.studentName, "整页", page.warning));
            }
            for (QuestionRegion question : questions) {
                Decision decision = getDecision(page.id, question.id);
                if (decision != null && decision.review && !decision.manual) {
                    items.add(new Anomaly(page.studentName, question.label, decision.reason));
                }
            }
        }
        return items;
    }

    public JSONObject toJson() throws JSONException {
        JSONObject root = new JSONObject();
        root.put("schema", SCHEMA_VERSION);
        root.put("id", id);
        root.put("createdAt", createdAt);
        root.put("updatedAt", updatedAt);
        root.put("analyzed", analyzed);
        root.put("referenceWidth", referenceWidth);
        root.put("referenceHeight", referenceHeight);

        JSONArray pageArray = new JSONArray();
        for (PageItem page : pages) pageArray.put(page.toJson());
        root.put("pages", pageArray);

        JSONArray questionArray = new JSONArray();
        for (QuestionRegion question : questions) questionArray.put(question.toJson());
        root.put("questions", questionArray);

        JSONArray decisionArray = new JSONArray();
        for (Decision decision : decisions.values()) decisionArray.put(decision.toJson());
        root.put("decisions", decisionArray);
        return root;
    }

    public static Project fromJson(JSONObject root) throws JSONException {
        Project project = new Project();
        project.id = root.optString("id", UUID.randomUUID().toString());
        project.createdAt = root.optLong("createdAt", System.currentTimeMillis());
        project.updatedAt = root.optLong("updatedAt", project.createdAt);
        project.analyzed = root.optBoolean("analyzed", false);
        project.referenceWidth = root.optInt("referenceWidth", 0);
        project.referenceHeight = root.optInt("referenceHeight", 0);

        JSONArray pages = root.optJSONArray("pages");
        if (pages != null) {
            for (int i = 0; i < pages.length(); i++) {
                project.pages.add(PageItem.fromJson(pages.getJSONObject(i)));
            }
        }
        JSONArray questions = root.optJSONArray("questions");
        if (questions != null) {
            for (int i = 0; i < questions.length(); i++) {
                project.questions.add(QuestionRegion.fromJson(questions.getJSONObject(i)));
            }
        }
        JSONArray decisions = root.optJSONArray("decisions");
        if (decisions != null) {
            for (int i = 0; i < decisions.length(); i++) {
                Decision decision = Decision.fromJson(decisions.getJSONObject(i));
                project.putDecision(decision);
            }
        }
        project.sortAndRelabelQuestions();
        return project;
    }

    public static final class PageItem {
        public String id = UUID.randomUUID().toString();
        public String studentName = "学生";
        public String displayName = "";
        public String sourceUri = "";
        public String localPath = "";
        public int pdfPageIndex = -1;
        public int order;
        public String warning = "";

        public boolean isPdfPage() {
            return pdfPageIndex >= 0;
        }

        JSONObject toJson() throws JSONException {
            JSONObject value = new JSONObject();
            value.put("id", id);
            value.put("studentName", studentName);
            value.put("displayName", displayName);
            value.put("sourceUri", sourceUri);
            value.put("localPath", localPath);
            value.put("pdfPageIndex", pdfPageIndex);
            value.put("order", order);
            value.put("warning", warning);
            return value;
        }

        static PageItem fromJson(JSONObject value) {
            PageItem page = new PageItem();
            page.id = value.optString("id", UUID.randomUUID().toString());
            page.studentName = value.optString("studentName", "学生");
            page.displayName = value.optString("displayName", page.studentName);
            page.sourceUri = value.optString("sourceUri", "");
            page.localPath = value.optString("localPath", "");
            page.pdfPageIndex = value.optInt("pdfPageIndex", -1);
            page.order = value.optInt("order", 0);
            page.warning = value.optString("warning", "");
            return page;
        }
    }

    public static final class QuestionRegion {
        public String id = UUID.randomUUID().toString();
        public String label = "";
        public float left = 0.025f;
        public float top = 0.05f;
        public float right = 0.975f;
        public float bottom = 0.20f;
        public int column;
        public boolean wholeProblem = true;
        public boolean autoLabel = true;

        public QuestionRegion copy() {
            QuestionRegion value = new QuestionRegion();
            value.id = id;
            value.label = label;
            value.left = left;
            value.top = top;
            value.right = right;
            value.bottom = bottom;
            value.column = column;
            value.wholeProblem = wholeProblem;
            value.autoLabel = autoLabel;
            return value;
        }

        public void normalize() {
            left = clamp(left, 0f, 0.98f);
            right = clamp(right, left + 0.02f, 1f);
            top = clamp(top, 0f, 0.98f);
            bottom = clamp(bottom, top + 0.02f, 1f);
        }

        JSONObject toJson() throws JSONException {
            JSONObject value = new JSONObject();
            value.put("id", id);
            value.put("label", label);
            value.put("left", left);
            value.put("top", top);
            value.put("right", right);
            value.put("bottom", bottom);
            value.put("column", column);
            value.put("wholeProblem", wholeProblem);
            value.put("autoLabel", autoLabel);
            return value;
        }

        static QuestionRegion fromJson(JSONObject value) {
            QuestionRegion region = new QuestionRegion();
            region.id = value.optString("id", UUID.randomUUID().toString());
            region.label = value.optString("label", "");
            region.left = (float) value.optDouble("left", 0.025);
            region.top = (float) value.optDouble("top", 0.05);
            region.right = (float) value.optDouble("right", 0.975);
            region.bottom = (float) value.optDouble("bottom", 0.20);
            region.column = value.optInt("column", 0);
            region.wholeProblem = value.optBoolean("wholeProblem", true);
            region.autoLabel = value.optBoolean("autoLabel", true);
            region.normalize();
            return region;
        }
    }

    public static final class Decision {
        public String pageId;
        public String questionId;
        public boolean correct;
        public float confidence;
        public boolean review;
        public boolean manual;
        public int markPixels;
        public String reason = "";

        public Decision(String pageId, String questionId) {
            this.pageId = pageId;
            this.questionId = questionId;
        }

        JSONObject toJson() throws JSONException {
            JSONObject value = new JSONObject();
            value.put("pageId", pageId);
            value.put("questionId", questionId);
            value.put("correct", correct);
            value.put("confidence", confidence);
            value.put("review", review);
            value.put("manual", manual);
            value.put("markPixels", markPixels);
            value.put("reason", reason);
            return value;
        }

        static Decision fromJson(JSONObject value) {
            Decision result = new Decision(value.optString("pageId"), value.optString("questionId"));
            result.correct = value.optBoolean("correct", true);
            result.confidence = (float) value.optDouble("confidence", 0.5);
            result.review = value.optBoolean("review", false);
            result.manual = value.optBoolean("manual", false);
            result.markPixels = value.optInt("markPixels", 0);
            result.reason = value.optString("reason", "");
            return result;
        }
    }

    public static final class QuestionStat {
        public final String questionId;
        public final String label;
        public int total;
        public int correct;
        public int wrong;
        public int review;

        QuestionStat(String questionId, String label) {
            this.questionId = questionId;
            this.label = label;
        }

        public double correctRate() {
            return total == 0 ? 0 : 100.0 * correct / total;
        }

        public double wrongRate() {
            return total == 0 ? 0 : 100.0 * wrong / total;
        }

        public String summary() {
            return String.format(Locale.CHINA, "正确 %d  ·  错误 %d  ·  正确率 %.1f%%", correct, wrong, correctRate());
        }
    }

    public static final class StudentStat {
        public final String pageId;
        public final String name;
        public int total;
        public int correct;
        public int wrong;
        public int review;

        StudentStat(String pageId, String name) {
            this.pageId = pageId;
            this.name = name;
        }

        public double correctRate() {
            return total == 0 ? 0 : 100.0 * correct / total;
        }

        public String summary() {
            return String.format(Locale.CHINA, "正确 %d  ·  错误 %d  ·  正确率 %.1f%%", correct, wrong, correctRate());
        }
    }

    public static final class Anomaly {
        public final String student;
        public final String question;
        public final String reason;

        Anomaly(String student, String question, String reason) {
            this.student = student;
            this.question = question;
            this.reason = reason == null ? "" : reason;
        }
    }

    private static float clamp(float value, float minimum, float maximum) {
        return Math.max(minimum, Math.min(maximum, value));
    }
}
