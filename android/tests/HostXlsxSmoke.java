package com.exercisemark.mobile.tests;

import com.exercisemark.mobile.export.XlsxExporter;
import com.exercisemark.mobile.model.Project;

import java.io.File;
import java.io.FileOutputStream;

public final class HostXlsxSmoke {
    public static void main(String[] args) throws Exception {
        if (args.length != 1) throw new IllegalArgumentException("Output path is required.");
        Project project = new Project();
        for (int i = 0; i < 3; i++) {
            Project.PageItem page = new Project.PageItem();
            page.id = "student-" + (i + 1);
            page.studentName = new String[]{"张三", "李四", "王五"}[i];
            page.displayName = page.studentName + ".jpg";
            page.order = i;
            project.pages.add(page);
        }
        for (int i = 0; i < 3; i++) {
            Project.QuestionRegion question = new Project.QuestionRegion();
            question.id = "question-" + (i + 1);
            question.label = "第" + (i + 1) + "题";
            question.autoLabel = false;
            project.questions.add(question);
        }
        boolean[][] values = new boolean[][]{
                {true, true, false},
                {true, false, false},
                {true, true, true}
        };
        for (int student = 0; student < project.pages.size(); student++) {
            for (int question = 0; question < project.questions.size(); question++) {
                Project.Decision decision = new Project.Decision(
                        project.pages.get(student).id, project.questions.get(question).id);
                decision.correct = values[student][question];
                decision.confidence = question == 2 ? 0.62f : 0.91f;
                decision.review = question == 2;
                decision.reason = question == 2 ? "形状不典型，建议复核" : "自动识别";
                project.putDecision(decision);
            }
        }
        project.pages.get(2).warning = "页面略暗";
        project.analyzed = true;
        File output = new File(args[0]);
        File parent = output.getParentFile();
        if (parent != null) parent.mkdirs();
        try (FileOutputStream stream = new FileOutputStream(output)) {
            XlsxExporter.write(project, stream);
        }
        System.out.println(output.getAbsolutePath() + " " + output.length());
    }
}
