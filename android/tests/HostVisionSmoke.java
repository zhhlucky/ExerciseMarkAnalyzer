package com.exercisemark.mobile.tests;

import com.exercisemark.mobile.model.Project;
import com.exercisemark.mobile.vision.ImagePipeline;
import com.exercisemark.mobile.vision.MarkClassifier;
import com.exercisemark.mobile.vision.QuestionDetector;

import java.awt.image.BufferedImage;
import java.io.File;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.HashMap;
import java.util.Map;
import java.util.Locale;
import java.util.Random;
import javax.imageio.ImageIO;

/** Deterministic host-side algorithm check; no emulator and no Android runtime required. */
public final class HostVisionSmoke {
    private static final int WIDTH = 1200;
    private static final int HEIGHT = 1680;
    private static final int QUESTIONS = 10;
    private static final int PAGES = 150;
    private static final int WHITE = 0xffffffff;
    private static final int PRINT = 0xff343a45;
    private static final int PRINT_BLUE = 0xff294c9f;
    private static final int RED = 0xffc9233c;
    private static final int BLUE = 0xff244fc4;
    private static final int BLACK = 0xff242424;

    public static void main(String[] args) throws Exception {
        int[] blank = createBlankPage();
        ArrayList<Project.QuestionRegion> regions = createRegions();
        ImagePipeline.BatchBaseline baseline = new ImagePipeline.BatchBaseline(WIDTH, HEIGHT);
        for (int i = 0; i < 8; i++) baseline.addPixels(blank, WIDTH, HEIGHT);

        QuestionDetector.Detection syntheticDetection = QuestionDetector.detectPixels(blank, WIDTH, HEIGHT);
        System.out.println("syntheticQuestionRegions=" + syntheticDetection.regions.size()
                + ", confidence=" + syntheticDetection.confidence);

        Random random = new Random(20260830L);
        int[] totals = new int[8];
        int[] correct = new int[8];
        String[] firstReason = new String[8];
        @SuppressWarnings("unchecked")
        Map<String, Integer>[] reasons = new Map[8];
        for (int i = 0; i < reasons.length; i++) reasons[i] = new HashMap<>();
        int total = 0;
        int matched = 0;
        long peakBytes = 0;
        long started = System.nanoTime();
        for (int pageIndex = 0; pageIndex < PAGES; pageIndex++) {
            int[] pixels = Arrays.copyOf(blank, blank.length);
            int[] states = new int[QUESTIONS];
            for (int q = 0; q < QUESTIONS; q++) {
                int state = random.nextInt(8);
                states[q] = state;
                drawState(pixels, regions.get(q), state, random);
            }
            for (int q = 0; q < QUESTIONS; q++) {
                int state = states[q];
                boolean expectedCorrect = state == 0 || state == 1 || state == 6;
                Project.Decision decision = MarkClassifier.classify(
                        pixels, WIDTH, HEIGHT, regions.get(q), baseline, "page-" + pageIndex);
                if (firstReason[state] == null) firstReason[state] = decision.correct + " / " + decision.reason;
                String reasonKey = decision.correct + "|" + decision.reason;
                reasons[state].put(reasonKey, reasons[state].getOrDefault(reasonKey, 0) + 1);
                totals[state]++;
                total++;
                if (decision.correct == expectedCorrect) {
                    correct[state]++;
                    matched++;
                }
            }
            long used = Runtime.getRuntime().totalMemory() - Runtime.getRuntime().freeMemory();
            peakBytes = Math.max(peakBytes, used);
        }
        double seconds = (System.nanoTime() - started) / 1_000_000_000.0;
        double accuracy = matched * 100.0 / total;
        System.out.printf(Locale.US, "pages=%d, decisions=%d, matched=%d, accuracy=%.2f%%, seconds=%.3f, peakMB=%.1f%n",
                PAGES, total, matched, accuracy, seconds, peakBytes / (1024.0 * 1024.0));
        String[] names = new String[]{"none", "tick-red", "cross-red", "circle", "partial", "question", "tick-blue", "cross-black"};
        for (int i = 0; i < names.length; i++) {
            System.out.printf(Locale.US, "%s=%d/%d %.2f%%%n", names[i], correct[i], totals[i],
                    totals[i] == 0 ? 0 : correct[i] * 100.0 / totals[i]);
            System.out.println("  first=" + firstReason[i]);
            System.out.println("  reasons=" + reasons[i]);
        }

        for (String path : args) {
            File file = new File(path);
            if (!file.isFile()) {
                System.out.println("sampleMissing=" + file.getAbsolutePath());
                continue;
            }
            BufferedImage image = ImageIO.read(file);
            if (image == null) continue;
            int width = image.getWidth();
            int height = image.getHeight();
            int[] pixels = image.getRGB(0, 0, width, height, null, 0, width);
            QuestionDetector.Detection detection = QuestionDetector.detectPixels(pixels, width, height);
            System.out.println("sample=" + file.getName() + ", regions=" + detection.regions.size()
                    + ", confidence=" + detection.confidence + ", message=" + detection.message);
            System.out.println("  diagnostic=" + detection.diagnostic);
        }

        if (syntheticDetection.regions.size() < 8 || syntheticDetection.regions.size() > 14) {
            throw new IllegalStateException("Synthetic question-number detection is outside tolerance.");
        }
        if (accuracy < 88.0) {
            throw new IllegalStateException("Synthetic mark accuracy is below 88%: " + accuracy);
        }
    }

    private static int[] createBlankPage() {
        int[] pixels = new int[WIDTH * HEIGHT];
        Arrays.fill(pixels, WHITE);
        for (int q = 0; q < QUESTIONS; q++) {
            int top = Math.round((0.025f + q * 0.096f) * HEIGHT);
            int center = top + 30;
            drawCircle(pixels, 42, center, 13, PRINT_BLUE, 4);
            drawLine(pixels, 80, center - 5, 520, center - 5, PRINT, 2);
            drawLine(pixels, 90, center + 24, 980, center + 24, 0xffa9adb5, 1);
            if (q < QUESTIONS - 1) drawLine(pixels, 32, top + 132, 1168, top + 132, 0xffd8dbe1, 1);
        }
        return pixels;
    }

    private static ArrayList<Project.QuestionRegion> createRegions() {
        ArrayList<Project.QuestionRegion> regions = new ArrayList<>();
        for (int q = 0; q < QUESTIONS; q++) {
            Project.QuestionRegion region = new Project.QuestionRegion();
            region.id = "q" + (q + 1);
            region.label = "第" + (q + 1) + "题";
            region.left = 0.018f;
            region.right = 0.982f;
            region.top = 0.018f + q * 0.096f;
            region.bottom = Math.min(0.995f, region.top + 0.094f);
            regions.add(region);
        }
        return regions;
    }

    private static void drawState(int[] pixels, Project.QuestionRegion region, int state, Random random) {
        int centerX = 900 + random.nextInt(61) - 30;
        int centerY = Math.round((region.top + region.bottom) * 0.5f * HEIGHT) + random.nextInt(17) - 8;
        int size = 47 + random.nextInt(22);
        int thickness = 2 + random.nextInt(2);
        int color = state == 6 ? BLUE : state == 7 ? BLACK : RED;
        switch (state) {
            case 0:
                return;
            case 1:
            case 6:
                drawLine(pixels, centerX - size / 2, centerY, centerX - size / 8, centerY + size / 3, color, thickness);
                drawLine(pixels, centerX - size / 8, centerY + size / 3, centerX + size / 2, centerY - size / 2, color, thickness);
                return;
            case 2:
            case 7:
                drawLine(pixels, centerX - size / 2, centerY - size / 2, centerX + size / 2, centerY + size / 2, color, thickness);
                drawLine(pixels, centerX + size / 2, centerY - size / 2, centerX - size / 2, centerY + size / 2, color, thickness);
                return;
            case 3:
                drawCircle(pixels, centerX, centerY, size / 2, color, thickness);
                return;
            case 4:
                drawLine(pixels, centerX - size / 6, centerY + size / 3, centerX + size / 2, centerY - size / 2, color, thickness);
                return;
            case 5:
                drawArcQuestion(pixels, centerX, centerY, size, color, thickness);
                return;
            default:
        }
    }

    private static void drawArcQuestion(int[] pixels, int cx, int cy, int size, int color, int thickness) {
        int radius = size / 3;
        int previousX = cx - radius;
        int previousY = cy - size / 3;
        for (int degree = 205; degree <= 510; degree += 12) {
            double angle = Math.toRadians(degree);
            int x = cx + (int) Math.round(Math.cos(angle) * radius);
            int y = cy - size / 3 + (int) Math.round(Math.sin(angle) * radius * 0.75);
            drawLine(pixels, previousX, previousY, x, y, color, thickness);
            previousX = x;
            previousY = y;
        }
        drawLine(pixels, previousX, previousY, cx, cy + size / 5, color, thickness);
        drawCircle(pixels, cx, cy + size / 2, Math.max(2, thickness), color, thickness);
    }

    private static void drawCircle(int[] pixels, int cx, int cy, int radius, int color, int thickness) {
        int steps = Math.max(36, radius * 8);
        int previousX = cx + radius;
        int previousY = cy;
        for (int i = 1; i <= steps; i++) {
            double angle = i * Math.PI * 2 / steps;
            int x = cx + (int) Math.round(Math.cos(angle) * radius);
            int y = cy + (int) Math.round(Math.sin(angle) * radius);
            drawLine(pixels, previousX, previousY, x, y, color, thickness);
            previousX = x;
            previousY = y;
        }
    }

    private static void drawLine(int[] pixels, int x1, int y1, int x2, int y2, int color, int thickness) {
        int dx = Math.abs(x2 - x1);
        int sx = x1 < x2 ? 1 : -1;
        int dy = -Math.abs(y2 - y1);
        int sy = y1 < y2 ? 1 : -1;
        int error = dx + dy;
        int x = x1;
        int y = y1;
        while (true) {
            stamp(pixels, x, y, color, thickness);
            if (x == x2 && y == y2) break;
            int twice = 2 * error;
            if (twice >= dy) { error += dy; x += sx; }
            if (twice <= dx) { error += dx; y += sy; }
        }
    }

    private static void stamp(int[] pixels, int cx, int cy, int color, int thickness) {
        int radius = Math.max(0, thickness - 1);
        for (int y = cy - radius; y <= cy + radius; y++) {
            if (y < 0 || y >= HEIGHT) continue;
            for (int x = cx - radius; x <= cx + radius; x++) {
                if (x < 0 || x >= WIDTH) continue;
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= radius * radius + 1) {
                    pixels[y * WIDTH + x] = color;
                }
            }
        }
    }
}
