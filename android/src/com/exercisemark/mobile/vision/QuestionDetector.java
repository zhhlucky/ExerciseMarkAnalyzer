package com.exercisemark.mobile.vision;

import android.graphics.Bitmap;

import com.exercisemark.mobile.model.Project;

import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.List;
import java.util.UUID;

/**
 * Lightweight, offline question-band proposal. It recognizes colored circled numbers first,
 * then "1、 / 1. / （1）"-sized leading glyph groups and horizontal section gaps. It deliberately
 * returns editable rectangles instead of pretending OCR certainty.
 */
public final class QuestionDetector {
    private QuestionDetector() { }

    public static final class Detection {
        public final ArrayList<Project.QuestionRegion> regions;
        public final float confidence;
        public final String message;
        public final String diagnostic;

        Detection(ArrayList<Project.QuestionRegion> regions, float confidence, String message, String diagnostic) {
            this.regions = regions;
            this.confidence = confidence;
            this.message = message;
            this.diagnostic = diagnostic;
        }
    }

    public static Detection detect(Bitmap page) {
        int[] pixels = new int[page.getWidth() * page.getHeight()];
        page.getPixels(pixels, 0, page.getWidth(), 0, 0, page.getWidth(), page.getHeight());
        return detectPixels(pixels, page.getWidth(), page.getHeight());
    }

    /** Host-testable entry point; Android Bitmap is not required. */
    public static Detection detectPixels(int[] sourcePixels, int sourceWidth, int sourceHeight) {
        int targetWidth = Math.min(620, sourceWidth);
        int targetHeight = Math.max(120, Math.round(targetWidth * sourceHeight / (float) sourceWidth));
        int[] pixels;
        if (targetWidth == sourceWidth && targetHeight == sourceHeight) {
            pixels = sourcePixels;
        } else {
            pixels = new int[targetWidth * targetHeight];
            for (int y = 0; y < targetHeight; y++) {
                int sy = Math.min(sourceHeight - 1, Math.round(y * (sourceHeight - 1f) / Math.max(1, targetHeight - 1)));
                for (int x = 0; x < targetWidth; x++) {
                    int sx = Math.min(sourceWidth - 1, Math.round(x * (sourceWidth - 1f) / Math.max(1, targetWidth - 1)));
                    pixels[y * targetWidth + x] = sourcePixels[sy * sourceWidth + sx];
                }
            }
        }

        ArrayList<Anchor> colored = detectColoredAnchors(pixels, targetWidth, targetHeight);
        ArrayList<Anchor> leading = detectLeadingGlyphAnchors(pixels, targetWidth, targetHeight);
        ArrayList<Anchor> parenthesized = detectParenthesizedAnchors(
                pixels, targetWidth, targetHeight, colored);
        ArrayList<Anchor> anchors = combineAnchors(
                colored, colored.size() >= 2 ? parenthesized : leading,
                targetWidth, targetHeight);
        boolean fallback = false;
        if (anchors.size() < 2) {
            anchors = detectSections(pixels, targetWidth, targetHeight);
            fallback = true;
        }
        if (anchors.size() < 2) {
            anchors = equalFallback(targetHeight, 8);
            fallback = true;
        }
        anchors = deduplicate(anchors, targetHeight);
        if (anchors.size() > 24) anchors = reduceCrowding(anchors, targetHeight, 24);
        ArrayList<Project.QuestionRegion> regions = buildRegions(anchors, targetHeight);
        float confidence;
        String message;
        if (!colored.isEmpty() && colored.size() >= Math.min(3, regions.size())) {
            confidence = Math.min(0.94f, 0.70f + colored.size() * 0.025f);
            message = "识别到 " + regions.size() + " 个题区；彩色题号已优先定位，请检查蓝框。";
        } else if (!fallback) {
            confidence = 0.58f;
            message = "识别到 " + regions.size() + " 个题号/小题起点；请拖动蓝框确认。";
        } else {
            confidence = 0.32f;
            message = "题号不够清晰，已按版面提出 " + regions.size() + " 个题区；请手动增删后保存。";
        }
        return new Detection(regions, confidence, message,
                "colored=" + anchorsText(colored, targetWidth, targetHeight)
                        + "; parentheses=" + anchorsText(parenthesized, targetWidth, targetHeight)
                        + "; leading=" + anchorsText(leading, targetWidth, targetHeight));
    }

    private static ArrayList<Anchor> detectColoredAnchors(int[] pixels, int width, int height) {
        boolean[] mask = new boolean[pixels.length];
        for (int i = 0; i < pixels.length; i++) {
            int color = pixels[i];
            int r = (color >>> 16) & 0xff;
            int g = (color >>> 8) & 0xff;
            int b = color & 0xff;
            int max = Math.max(r, Math.max(g, b));
            int min = Math.min(r, Math.min(g, b));
            boolean blue = b > r + 18 && b > g + 5 && max - min > 28;
            boolean purple = b > g + 14 && r > g + 8 && max - min > 30;
            mask[i] = (blue || purple) && ImagePipeline.luminance(color) < 205;
        }
        boolean[] visited = new boolean[mask.length];
        int[] queue = new int[mask.length];
        ArrayList<Anchor> result = new ArrayList<>();
        for (int start = 0; start < mask.length; start++) {
            if (!mask[start] || visited[start]) continue;
            int head = 0, tail = 0;
            queue[tail++] = start;
            visited[start] = true;
            int count = 0;
            int minX = width, minY = height, maxX = 0, maxY = 0;
            while (head < tail) {
                int index = queue[head++];
                int x = index % width;
                int y = index / width;
                count++;
                minX = Math.min(minX, x); maxX = Math.max(maxX, x);
                minY = Math.min(minY, y); maxY = Math.max(maxY, y);
                for (int oy = -1; oy <= 1; oy++) {
                    int ny = y + oy;
                    if (ny < 0 || ny >= height) continue;
                    for (int ox = -1; ox <= 1; ox++) {
                        if (ox == 0 && oy == 0) continue;
                        int nx = x + ox;
                        if (nx < 0 || nx >= width) continue;
                        int next = ny * width + nx;
                        if (mask[next] && !visited[next]) {
                            visited[next] = true;
                            queue[tail++] = next;
                        }
                    }
                }
            }
            int boxWidth = maxX - minX + 1;
            int boxHeight = maxY - minY + 1;
            float aspect = boxWidth / (float) Math.max(1, boxHeight);
            float occupancy = count / (float) Math.max(1, boxWidth * boxHeight);
            float centerX = (minX + maxX) * 0.5f;
            boolean margin = centerX < width * 0.18f;
            if (margin && count >= 10 && boxWidth >= 5 && boxHeight >= 5
                    && boxWidth <= width * 0.085f && boxHeight <= height * 0.045f
                    && aspect > 0.48f && aspect < 1.9f && occupancy > 0.13f) {
                result.add(new Anchor(centerX, (minY + maxY) * 0.5f, 1.0f, true, boxWidth));
            }
        }
        return deduplicateColored(result, height);
    }

    private static ArrayList<Anchor> deduplicateColored(List<Anchor> source, int height) {
        ArrayList<Anchor> sorted = new ArrayList<>(source);
        Collections.sort(sorted, BY_Y);
        ArrayList<Anchor> result = new ArrayList<>();
        float tolerance = Math.max(7f, height * 0.040f);
        for (Anchor anchor : sorted) {
            if (result.isEmpty()) {
                result.add(anchor);
                continue;
            }
            Anchor previous = result.get(result.size() - 1);
            if (anchor.y - previous.y <= tolerance) {
                if (anchor.score > previous.score + 0.01f
                        || (Math.abs(anchor.score - previous.score) <= 0.01f && anchor.x < previous.x)) {
                    result.set(result.size() - 1, anchor);
                }
            } else {
                result.add(anchor);
            }
        }
        return result;
    }

    private static ArrayList<Anchor> detectParenthesizedAnchors(
            int[] pixels, int width, int height, ArrayList<Anchor> primarySource) {
        ArrayList<Anchor> result = new ArrayList<>();
        if (primarySource.size() < 2) return result;
        int xLimit = Math.min(width, Math.max(1, Math.round(width * 0.31f)));
        boolean[] dark = new boolean[width * height];
        for (int y = 0; y < height; y++) {
            int row = y * width;
            for (int x = 0; x < xLimit; x++) {
                int color = pixels[row + x];
                int r = (color >>> 16) & 0xff;
                int g = (color >>> 8) & 0xff;
                int b = color & 0xff;
                int max = Math.max(r, Math.max(g, b));
                int min = Math.min(r, Math.min(g, b));
                dark[row + x] = ImagePipeline.luminance(color) <= 168 && max - min <= 62;
            }
        }
        ArrayList<Glyph> glyphs = glyphComponents(dark, width, height, xLimit);
        ArrayList<Anchor> primary = new ArrayList<>(primarySource);
        Collections.sort(primary, BY_Y);
        float maximumGap = Math.max(5f, width * 0.018f);
        for (int primaryIndex = 0; primaryIndex < primary.size(); primaryIndex++) {
            Anchor parent = primary.get(primaryIndex);
            float parentBottom = primaryIndex + 1 < primary.size()
                    ? primary.get(primaryIndex + 1).y : height;
            float expectedLeft = parent.x - parent.width * 0.5f + width * 0.043f;
            for (Glyph first : glyphs) {
                if (first.centerY() <= parent.y + height * 0.014f
                        || first.centerY() >= parentBottom - height * 0.008f
                        || Math.abs(first.minX - expectedLeft) > width * 0.028f
                        || !looksLikeParenthesis(dark, width, first, true)) {
                    continue;
                }
                Glyph middleMatch = null;
                Glyph lastMatch = null;
                for (Glyph middle : glyphs) {
                    float middleGap = middle.minX - first.maxX - 1;
                    if (middleGap < -1 || middleGap > maximumGap
                            || middle.minX <= first.minX
                            || Math.abs(middle.centerY() - first.centerY())
                            > Math.max(first.height(), middle.height()) * 0.42f
                            || middle.width() > middle.height() * 1.18f) {
                        continue;
                    }
                    for (Glyph last : glyphs) {
                        float lastGap = last.minX - middle.maxX - 1;
                        if (lastGap < -1 || lastGap > maximumGap
                                || last.minX <= middle.minX
                                || Math.abs(last.centerY() - first.centerY())
                                > Math.max(first.height(), last.height()) * 0.42f
                                || !looksLikeParenthesis(dark, width, last, false)
                                || last.maxX - first.minX + 1 > width * 0.068f) {
                            continue;
                        }
                        middleMatch = middle;
                        lastMatch = last;
                        break;
                    }
                    if (lastMatch != null) break;
                }
                if (middleMatch != null && lastMatch != null) {
                    int minX = first.minX;
                    int maxX = lastMatch.maxX;
                    int minY = Math.min(first.minY, Math.min(middleMatch.minY, lastMatch.minY));
                    int maxY = Math.max(first.maxY, Math.max(middleMatch.maxY, lastMatch.maxY));
                    result.add(new Anchor((minX + maxX) * 0.5f, (minY + maxY) * 0.5f,
                            0.76f, false, maxX - minX + 1));
                }
            }
        }
        return deduplicate(result, height);
    }

    private static ArrayList<Glyph> glyphComponents(boolean[] dark, int width, int height, int xLimit) {
        boolean[] visited = new boolean[dark.length];
        int[] queue = new int[Math.max(1, xLimit * height)];
        ArrayList<Glyph> result = new ArrayList<>();
        for (int y = 0; y < height; y++) {
            for (int x = 0; x < xLimit; x++) {
                int start = y * width + x;
                if (!dark[start] || visited[start]) continue;
                int head = 0, tail = 0;
                queue[tail++] = start;
                visited[start] = true;
                Glyph glyph = new Glyph(width, height);
                while (head < tail) {
                    int index = queue[head++];
                    int px = index % width;
                    int py = index / width;
                    glyph.add(px, py);
                    for (int oy = -1; oy <= 1; oy++) {
                        int ny = py + oy;
                        if (ny < 0 || ny >= height) continue;
                        for (int ox = -1; ox <= 1; ox++) {
                            if (ox == 0 && oy == 0) continue;
                            int nx = px + ox;
                            if (nx < 0 || nx >= xLimit) continue;
                            int next = ny * width + nx;
                            if (dark[next] && !visited[next]) {
                                visited[next] = true;
                                queue[tail++] = next;
                            }
                        }
                    }
                }
                if (glyph.width() >= 1
                        && glyph.width() <= Math.max(15, width * 0.03f)
                        && glyph.height() >= 5
                        && glyph.height() <= Math.max(24, height * 0.028f)
                        && glyph.area >= 3) {
                    result.add(glyph);
                }
            }
        }
        return result;
    }

    private static boolean looksLikeParenthesis(
            boolean[] pixels, int imageWidth, Glyph glyph, boolean leftParenthesis) {
        int glyphHeight = glyph.height();
        int glyphWidth = glyph.width();
        if (glyphHeight < 7 || glyphWidth < 2 || glyphWidth > glyphHeight * 0.64f) return false;
        double topSum = 0, middleSum = 0, bottomSum = 0;
        int topCount = 0, middleCount = 0, bottomCount = 0, occupiedRows = 0;
        for (int y = glyph.minY; y <= glyph.maxY; y++) {
            boolean occupied = false;
            double fraction = (y - glyph.minY + 0.5) / glyphHeight;
            for (int x = glyph.minX; x <= glyph.maxX; x++) {
                if (!pixels[y * imageWidth + x]) continue;
                occupied = true;
                double localX = x - glyph.minX;
                if (fraction < 0.30) { topSum += localX; topCount++; }
                else if (fraction > 0.70) { bottomSum += localX; bottomCount++; }
                else { middleSum += localX; middleCount++; }
            }
            if (occupied) occupiedRows++;
        }
        if (topCount == 0 || middleCount == 0 || bottomCount == 0
                || occupiedRows < glyphHeight * 0.70f) return false;
        double edgeCenter = ((topSum / topCount) + (bottomSum / bottomCount)) * 0.5;
        double middleCenter = middleSum / middleCount;
        return leftParenthesis ? edgeCenter - middleCenter >= 0.24
                : middleCenter - edgeCenter >= 0.24;
    }

    private static ArrayList<Anchor> detectLeadingGlyphAnchors(int[] pixels, int width, int height) {
        int[] rowInk = new int[height];
        int grayThreshold = estimateInkThreshold(pixels);
        int inspectWidth = Math.round(width * 0.24f);
        for (int y = 0; y < height; y++) {
            int count = 0;
            int row = y * width;
            for (int x = 0; x < inspectWidth; x++) {
                if (ImagePipeline.luminance(pixels[row + x]) < grayThreshold) count++;
            }
            rowInk[y] = count;
        }
        ArrayList<int[]> bands = new ArrayList<>();
        int minimum = Math.max(2, width / 260);
        int start = -1;
        for (int y = 1; y < height - 1; y++) {
            boolean active = rowInk[y] >= minimum || (rowInk[y - 1] >= minimum && rowInk[y + 1] >= minimum);
            if (active && start < 0) start = y;
            if (!active && start >= 0) {
                if (y - start >= 3 && y - start <= height * 0.048f) bands.add(new int[]{start, y - 1});
                start = -1;
            }
        }
        ArrayList<Anchor> result = new ArrayList<>();
        for (int[] band : bands) {
            int bandTop = band[0];
            int bandBottom = band[1];
            int[] columns = new int[inspectWidth];
            for (int y = bandTop; y <= bandBottom; y++) {
                int row = y * width;
                for (int x = 0; x < inspectWidth; x++) {
                    if (ImagePipeline.luminance(pixels[row + x]) < grayThreshold) columns[x]++;
                }
            }
            int first = -1;
            for (int x = Math.max(1, width / 200); x < inspectWidth; x++) {
                if (columns[x] > 0) { first = x; break; }
            }
            if (first < 0 || first > width * 0.18f) continue;
            int gapNeed = Math.max(4, Math.round(width * 0.008f));
            int lastInk = first;
            int gap = 0;
            int end = -1;
            for (int x = first; x < inspectWidth; x++) {
                if (columns[x] > 0) {
                    lastInk = x;
                    gap = 0;
                } else {
                    gap++;
                    if (gap >= gapNeed) {
                        end = lastInk;
                        break;
                    }
                }
            }
            if (end < 0) continue;
            int leadingWidth = end - first + 1;
            if (leadingWidth < 3 || leadingWidth > width * 0.078f) continue;
            boolean hasFollowingText = false;
            for (int x = end + gapNeed; x < inspectWidth; x++) {
                if (columns[x] > 0) { hasFollowingText = true; break; }
            }
            if (!hasFollowingText) continue;
            float score = 0.56f;
            if (first < width * 0.09f) score += 0.16f;
            if (leadingWidth < width * 0.052f) score += 0.08f;
            float y = (bandTop + bandBottom) * 0.5f;
            result.add(new Anchor(first + leadingWidth * 0.5f, y, score, false, leadingWidth));
        }
        return deduplicate(result, height);
    }

    private static ArrayList<Anchor> combineAnchors(
            ArrayList<Anchor> colored, ArrayList<Anchor> leading, int width, int height) {
        ArrayList<Anchor> result = new ArrayList<>();
        result.addAll(colored);
        if (colored.size() >= 2) {
            Collections.sort(colored, BY_Y);
            for (int primaryIndex = 0; primaryIndex < colored.size(); primaryIndex++) {
                float top = colored.get(primaryIndex).y + height * 0.018f;
                float bottom = primaryIndex + 1 < colored.size()
                        ? colored.get(primaryIndex + 1).y - height * 0.012f
                        : height * 0.97f;
                ArrayList<Anchor> inside = new ArrayList<>();
                for (Anchor candidate : leading) {
                    if (candidate.y > top && candidate.y < bottom
                            && candidate.x > width * 0.055f && candidate.x < width * 0.23f) {
                        inside.add(candidate);
                    }
                }
                Collections.sort(inside, new Comparator<Anchor>() {
                    @Override public int compare(Anchor a, Anchor b) {
                        int score = Float.compare(b.score, a.score);
                        return score != 0 ? score : Float.compare(a.y, b.y);
                    }
                });
                int take = Math.min(4, inside.size());
                for (int i = 0; i < take; i++) result.add(inside.get(i));
            }
        } else {
            for (Anchor candidate : leading) {
                if (candidate.score >= 0.62f) result.add(candidate);
            }
        }
        return deduplicate(result, height);
    }

    private static ArrayList<Anchor> detectSections(int[] pixels, int width, int height) {
        int threshold = estimateInkThreshold(pixels);
        int[] rows = new int[height];
        for (int y = 0; y < height; y++) {
            int row = y * width;
            int count = 0;
            for (int x = Math.round(width * 0.02f); x < width * 0.98f; x++) {
                if (ImagePipeline.luminance(pixels[row + x]) < threshold) count++;
            }
            rows[y] = count;
        }
        boolean[] content = new boolean[height];
        int minimum = Math.max(4, width / 160);
        for (int y = 0; y < height; y++) content[y] = rows[y] >= minimum;
        ArrayList<Anchor> result = new ArrayList<>();
        int lastContent = -1;
        int blankStart = -1;
        for (int y = 1; y < height - 1; y++) {
            if (!content[y]) {
                if (blankStart < 0) blankStart = y;
            } else {
                if (blankStart >= 0 && lastContent >= 0) {
                    int blank = y - blankStart;
                    if (blank >= height * 0.022f && y > height * 0.04f && y < height * 0.96f) {
                        result.add(new Anchor(width * 0.04f, y, 0.35f, false, 1));
                    }
                }
                blankStart = -1;
                lastContent = y;
            }
        }
        if (result.isEmpty()) return equalFallback(height, 8);
        if (result.get(0).y > height * 0.12f) {
            result.add(0, new Anchor(width * 0.04f, Math.max(height * 0.035f, result.get(0).y - height * 0.09f), 0.3f, false, 1));
        }
        return result;
    }

    private static ArrayList<Anchor> equalFallback(int height, int count) {
        ArrayList<Anchor> result = new ArrayList<>();
        float top = height * 0.055f;
        float bottom = height * 0.965f;
        for (int i = 0; i < count; i++) {
            result.add(new Anchor(10f, top + (bottom - top) * i / count, 0.2f, false, 1));
        }
        return result;
    }

    private static ArrayList<Anchor> deduplicate(List<Anchor> source, int height) {
        ArrayList<Anchor> sorted = new ArrayList<>(source);
        Collections.sort(sorted, BY_Y);
        ArrayList<Anchor> result = new ArrayList<>();
        float tolerance = Math.max(5f, height * 0.012f);
        for (Anchor anchor : sorted) {
            if (anchor.y < height * 0.018f || anchor.y > height * 0.985f) continue;
            if (result.isEmpty()) {
                result.add(anchor);
                continue;
            }
            Anchor previous = result.get(result.size() - 1);
            if (Math.abs(anchor.y - previous.y) <= tolerance) {
                if (anchor.score > previous.score) result.set(result.size() - 1, anchor);
            } else {
                result.add(anchor);
            }
        }
        return result;
    }

    private static ArrayList<Anchor> reduceCrowding(ArrayList<Anchor> source, int height, int maximum) {
        ArrayList<Anchor> kept = new ArrayList<>(source);
        while (kept.size() > maximum) {
            int removeIndex = 0;
            float worst = Float.MAX_VALUE;
            for (int i = 0; i < kept.size(); i++) {
                Anchor item = kept.get(i);
                float spacing = height;
                if (i > 0) spacing = Math.min(spacing, item.y - kept.get(i - 1).y);
                if (i + 1 < kept.size()) spacing = Math.min(spacing, kept.get(i + 1).y - item.y);
                float value = item.score + spacing / height;
                if (value < worst) { worst = value; removeIndex = i; }
            }
            kept.remove(removeIndex);
        }
        return kept;
    }

    private static ArrayList<Project.QuestionRegion> buildRegions(ArrayList<Anchor> anchors, int height) {
        Collections.sort(anchors, BY_Y);
        ArrayList<Project.QuestionRegion> regions = new ArrayList<>();
        for (int i = 0; i < anchors.size(); i++) {
            float top = Math.max(0f, anchors.get(i).y / height - 0.010f);
            float bottom = i + 1 < anchors.size()
                    ? Math.max(top + 0.025f, anchors.get(i + 1).y / height - 0.012f)
                    : 0.985f;
            Project.QuestionRegion region = new Project.QuestionRegion();
            region.id = UUID.randomUUID().toString();
            region.label = "第" + (i + 1) + "题";
            region.autoLabel = true;
            region.left = 0.018f;
            region.right = 0.982f;
            region.top = top;
            region.bottom = Math.min(0.995f, bottom);
            region.wholeProblem = true; // Multiple blanks/drawing parts aggregate: any error makes the question wrong.
            region.normalize();
            regions.add(region);
        }
        return regions;
    }

    private static int estimateInkThreshold(int[] pixels) {
        int[] histogram = new int[256];
        for (int i = 0; i < pixels.length; i += 2) histogram[ImagePipeline.luminance(pixels[i])]++;
        int total = 0;
        long sum = 0;
        for (int i = 0; i < 256; i++) { total += histogram[i]; sum += (long) i * histogram[i]; }
        long background = 0;
        int weightBackground = 0;
        double best = -1;
        int threshold = 150;
        for (int i = 0; i < 256; i++) {
            weightBackground += histogram[i];
            if (weightBackground == 0) continue;
            int foreground = total - weightBackground;
            if (foreground == 0) break;
            background += (long) i * histogram[i];
            double meanBack = background / (double) weightBackground;
            double meanFore = (sum - background) / (double) foreground;
            double between = (double) weightBackground * foreground * (meanBack - meanFore) * (meanBack - meanFore);
            if (between > best) { best = between; threshold = i; }
        }
        return Math.max(105, Math.min(188, threshold + 12));
    }

    private static final Comparator<Anchor> BY_Y = new Comparator<Anchor>() {
        @Override public int compare(Anchor a, Anchor b) { return Float.compare(a.y, b.y); }
    };

    private static String anchorsText(List<Anchor> anchors, int width, int height) {
        StringBuilder text = new StringBuilder().append(anchors.size()).append('[');
        for (int i = 0; i < anchors.size(); i++) {
            if (i > 0) text.append(',');
            Anchor anchor = anchors.get(i);
            text.append(Math.round(anchor.x * 1000f / width)).append(':')
                    .append(Math.round(anchor.y * 1000f / height)).append(':')
                    .append(Math.round(anchor.score * 100)).append(':')
                    .append(Math.round(anchor.width * 1000f / width));
        }
        return text.append(']').toString();
    }

    private static final class Anchor {
        final float x;
        final float y;
        final float score;
        final boolean colored;
        final int width;

        Anchor(float x, float y, float score, boolean colored, int width) {
            this.x = x;
            this.y = y;
            this.score = score;
            this.colored = colored;
            this.width = width;
        }
    }

    private static final class Glyph {
        int minX;
        int minY;
        int maxX;
        int maxY;
        int area;

        Glyph(int width, int height) {
            minX = width;
            minY = height;
        }

        void add(int x, int y) {
            minX = Math.min(minX, x);
            minY = Math.min(minY, y);
            maxX = Math.max(maxX, x);
            maxY = Math.max(maxY, y);
            area++;
        }

        int width() { return maxX - minX + 1; }
        int height() { return maxY - minY + 1; }
        float centerY() { return (minY + maxY) * 0.5f; }
    }
}
