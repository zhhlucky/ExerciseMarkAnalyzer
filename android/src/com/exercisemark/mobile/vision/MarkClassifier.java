package com.exercisemark.mobile.vision;

import android.graphics.Bitmap;

import com.exercisemark.mobile.model.Project;

import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.List;

/**
 * Geometry classifier for thin red/blue/black pen marks. No model file or network is used.
 * It is intentionally conservative: an incomplete tick, slash, circle, question mark or
 * unrecognized prominent coloured mark is wrong and flagged for review when confidence is low.
 */
public final class MarkClassifier {
    private MarkClassifier() { }

    public static int[] readPixels(Bitmap bitmap) {
        int[] pixels = new int[bitmap.getWidth() * bitmap.getHeight()];
        bitmap.getPixels(pixels, 0, bitmap.getWidth(), 0, 0, bitmap.getWidth(), bitmap.getHeight());
        return pixels;
    }

    public static Project.Decision classify(
            int[] pagePixels,
            int pageWidth,
            int pageHeight,
            Project.QuestionRegion region,
            ImagePipeline.BatchBaseline baseline,
            String pageId) {
        Project.Decision decision = new Project.Decision(pageId, region.id);
        int left = clamp(Math.round(region.left * pageWidth), 0, pageWidth - 1);
        int top = clamp(Math.round(region.top * pageHeight), 0, pageHeight - 1);
        int right = clamp(Math.round(region.right * pageWidth), left + 1, pageWidth);
        int bottom = clamp(Math.round(region.bottom * pageHeight), top + 1, pageHeight);
        int width = right - left;
        int height = bottom - top;
        if (width < 12 || height < 12) {
            decision.correct = true;
            decision.confidence = 0.2f;
            decision.review = true;
            decision.reason = "题区太小，无法可靠判定";
            return decision;
        }

        boolean[] mask = new boolean[width * height];
        boolean[] colored = new boolean[width * height];
        int rawMarkPixels = 0;
        for (int y = 1; y < height - 1; y++) {
            int pageY = top + y;
            int pageRow = pageY * pageWidth;
            int row = y * width;
            for (int x = 1; x < width - 1; x++) {
                int pageX = left + x;
                int color = pagePixels[pageRow + pageX];
                boolean red = ImagePipeline.isRedInk(color);
                boolean blue = ImagePipeline.isBlueInk(color);
                boolean chromatic = red || blue;
                if (chromatic && baseline != null
                        && baseline.stablePrintedColor(pageX, pageY, pageWidth, pageHeight, red)) {
                    chromatic = false;
                }
                int lum = ImagePipeline.luminance(color);
                int baseLum = baseline == null ? lum : baseline.paperLuminance(pageX, pageY, pageWidth, pageHeight);
                boolean addedDark = baseline != null && baseline.count() >= 3
                        && lum < 165 && baseLum - lum >= 62;
                if (chromatic || addedDark) {
                    int index = row + x;
                    mask[index] = true;
                    colored[index] = chromatic;
                    rawMarkPixels++;
                }
            }
        }

        if (rawMarkPixels == 0) {
            return noMark(decision, 0.94f, "未发现批改符号，判为正确");
        }
        mask = removeIsolated(mask, width, height);
        mask = bridgeOnePixelGaps(mask, width, height);
        ArrayList<Component> components = components(mask, colored, width, height);
        int minimumPixels = Math.max(5, Math.round(width * height * 0.000018f));
        int minimumSpan = Math.max(8, Math.round(Math.min(width, height) * 0.028f));
        ArrayList<Component> significant = new ArrayList<>();
        for (Component component : components) {
            int span = Math.max(component.boxWidth(), component.boxHeight());
            if (component.count >= minimumPixels && span >= minimumSpan) significant.add(component);
        }

        if (significant.isEmpty()) {
            return noMark(decision, 0.78f, "只发现零散像素，未视为批改符号");
        }
        Collections.sort(significant, new Comparator<Component>() {
            @Override public int compare(Component a, Component b) { return Integer.compare(b.count, a.count); }
        });

        Evidence overall = new Evidence();
        int acceptedPixels = 0;
        for (Component component : significant) {
            Evidence evidence = analyze(component, mask, width, height);
            // Neutral additions include student answers. Only count them when geometry actually
            // resembles a teacher symbol; coloured pen marks are allowed to remain conservative.
            if (!component.hasColor && !evidence.recognized()) continue;
            acceptedPixels += component.count;
            overall.merge(evidence);
        }
        detectQuestionMarkPairs(components, overall);
        decision.markPixels = acceptedPixels;

        if (acceptedPixels == 0 && !overall.questionMark) {
            return noMark(decision, 0.70f, "深色新增笔迹更像学生作答，未视为批改符号");
        }
        if (overall.cross) {
            return wrong(decision, overall.crossScore, "识别到叉号/交叉笔迹");
        }
        if (overall.circle) {
            return wrong(decision, overall.circleScore, "识别到圈画或闭合错误标记");
        }
        if (overall.questionMark) {
            return wrong(decision, Math.max(0.72f, overall.questionScore), "识别到问号式批改标记");
        }
        if (overall.halfTick || overall.slash) {
            return wrong(decision, Math.max(overall.halfTickScore, overall.slashScore), "识别到半勾、单划线或不完整符号");
        }
        if (overall.tick && !overall.unknownProminent) {
            decision.correct = true;
            decision.confidence = clamp(overall.tickScore, 0.62f, 0.96f);
            decision.review = decision.confidence < 0.70f;
            decision.reason = "识别到完整对勾，判为正确";
            return decision;
        }
        if (overall.positiveAnnotation && !overall.unknownProminent) {
            decision.correct = true;
            decision.confidence = 0.66f;
            decision.review = true;
            decision.reason = "发现右上方小型批注，暂按正确并建议复核";
            return decision;
        }
        if (overall.unknownProminent) {
            decision.correct = false;
            decision.confidence = 0.58f;
            decision.review = true;
            decision.reason = "发现明显批改笔迹但形状不典型，按错误并建议复核";
            return decision;
        }
        return noMark(decision, 0.62f, "未形成明确错误符号，暂按正确并建议复核");
    }

    private static Evidence analyze(Component component, boolean[] fullMask, int fullWidth, int fullHeight) {
        Evidence result = new Evidence();
        int boxWidth = component.boxWidth();
        int boxHeight = component.boxHeight();
        int span = Math.max(boxWidth, boxHeight);
        if (span < 6) return result;
        boolean[] local = new boolean[boxWidth * boxHeight];
        for (int i = 0; i < component.points.size; i++) {
            int index = component.points.values[i];
            int x = index % fullWidth - component.minX;
            int y = index / fullWidth - component.minY;
            local[y * boxWidth + x] = true;
        }

        float diagDown = diagonalContinuity(local, boxWidth, boxHeight, true);
        float diagUp = diagonalContinuity(local, boxWidth, boxHeight, false);
        float horizontal = directionContinuity(local, boxWidth, boxHeight, 1, 0);
        float vertical = directionContinuity(local, boxWidth, boxHeight, 0, 1);
        float aspect = boxWidth / (float) Math.max(1, boxHeight);

        CircleEvidence circle = circleEvidence(local, boxWidth, boxHeight, component.count);
        if (circle.score >= 0.67f && boxWidth >= 12 && boxHeight >= 12) {
            result.circle = true;
            result.circleScore = circle.score;
        }

        float bottomLeft = quadrantDensity(local, boxWidth, boxHeight, 0f, 0.42f, 0.63f, 1f);
        float bottomRight = quadrantDensity(local, boxWidth, boxHeight, 0.58f, 1f, 0.63f, 1f);
        float topLeft = quadrantDensity(local, boxWidth, boxHeight, 0f, 0.42f, 0f, 0.37f);
        float topRight = quadrantDensity(local, boxWidth, boxHeight, 0.58f, 1f, 0f, 0.37f);
        boolean allCorners = topLeft > 0.015f && topRight > 0.015f
                && bottomLeft > 0.015f && bottomRight > 0.015f;
        TickEvidence tick = tickEvidence(local, boxWidth, boxHeight, diagDown, diagUp);
        float crossScore = clamp((diagDown + diagUp) * 0.72f
                + (allCorners ? 0.33f : 0f) - Math.abs(diagDown - diagUp) * 0.25f, 0f, 1f);
        if (crossScore >= 0.63f && allCorners && !result.circle && !tick.complete) {
            result.cross = true;
            result.crossScore = crossScore;
        }

        if (tick.complete && !result.cross && !result.circle) {
            result.tick = true;
            result.tickScore = tick.score;
        } else if (tick.oneArm && !result.cross && !result.circle) {
            result.halfTick = true;
            result.halfTickScore = tick.score;
        }

        float slashScore = Math.max(diagDown, diagUp);
        if (!result.tick && !result.cross && !result.circle
                && slashScore > 0.43f && Math.min(diagDown, diagUp) < 0.23f
                && span >= 10) {
            result.slash = true;
            result.slashScore = clamp(0.48f + slashScore * 0.42f, 0f, 0.90f);
        }

        float occupied = component.count / (float) (boxWidth * boxHeight);
        boolean smallAnnotation = component.hasColor
                && component.centerX() > fullWidth * 0.62f
                && component.centerY() < fullHeight * 0.38f
                && boxHeight < fullHeight * 0.23f
                && span < Math.max(fullWidth, fullHeight) * 0.25f;
        if (smallAnnotation && !result.cross && !result.circle && !result.slash) {
            result.positiveAnnotation = true;
        }
        if (component.hasColor && !result.recognized() && !result.positiveAnnotation) {
            boolean prominent = span >= Math.max(12, Math.min(fullWidth, fullHeight) * 0.07f)
                    || component.count >= Math.max(18, fullWidth * fullHeight * 0.00012f)
                    || occupied > 0.10f;
            result.unknownProminent = prominent;
        }
        return result;
    }

    private static TickEvidence tickEvidence(boolean[] mask, int width, int height, float diagDown, float diagUp) {
        int bottomStart = Math.max(0, Math.round(height * 0.70f));
        long xSum = 0;
        int bottomCount = 0;
        int bottomMinX = width;
        int bottomMaxX = -1;
        for (int y = bottomStart; y < height; y++) {
            for (int x = 0; x < width; x++) {
                if (mask[y * width + x]) {
                    xSum += x;
                    bottomCount++;
                    bottomMinX = Math.min(bottomMinX, x);
                    bottomMaxX = Math.max(bottomMaxX, x);
                }
            }
        }
        if (bottomCount == 0) return new TickEvidence(false, false, 0f);
        float vertexX = xSum / (float) bottomCount;
        float bottomSpread = (bottomMaxX - bottomMinX + 1) / (float) width;
        boolean vertexPosition = vertexX >= width * 0.10f && vertexX <= width * 0.72f;
        int leftUpper = 0;
        int rightUpper = 0;
        int total = 0;
        int belowWideLeft = 0;
        int belowWideRight = 0;
        for (int y = 0; y < height; y++) {
            for (int x = 0; x < width; x++) {
                if (!mask[y * width + x]) continue;
                total++;
                if (x < vertexX - width * 0.06f && y < height * 0.67f) leftUpper++;
                if (x > vertexX + width * 0.08f && y < height * 0.67f) rightUpper++;
                if (y > height * 0.68f && x < width * 0.30f) belowWideLeft++;
                if (y > height * 0.68f && x > width * 0.70f) belowWideRight++;
            }
        }
        float leftRatio = leftUpper / (float) Math.max(1, total);
        float rightRatio = rightUpper / (float) Math.max(1, total);
        boolean hasLeft = leftRatio > 0.055f;
        boolean hasRight = rightRatio > 0.075f;
        boolean xBottom = belowWideLeft > total * 0.035f && belowWideRight > total * 0.035f;
        float directionBalance = Math.min(diagDown, diagUp) / Math.max(0.001f, Math.max(diagDown, diagUp));
        float score = 0.30f
                + (hasLeft ? 0.17f : 0f)
                + (hasRight ? 0.24f : 0f)
                + (vertexPosition ? 0.10f : 0f)
                + Math.min(0.16f, (diagDown + diagUp) * 0.18f)
                + (bottomSpread < 0.44f ? 0.09f : 0f)
                - (xBottom ? 0.30f : 0f);
        boolean complete = hasLeft && hasRight && vertexPosition && bottomSpread < 0.55f
                && directionBalance > 0.22f && !xBottom && score >= 0.63f;
        boolean oneArm = !complete && (hasLeft ^ hasRight)
                && Math.max(diagDown, diagUp) > 0.34f;
        return new TickEvidence(complete, oneArm, clamp(score, 0f, 0.96f));
    }

    private static CircleEvidence circleEvidence(boolean[] mask, int width, int height, int count) {
        if (width < 8 || height < 8) return new CircleEvidence(0f);
        float cx = (width - 1) * 0.5f;
        float cy = (height - 1) * 0.5f;
        int[] bins = new int[20];
        float[] radialMax = new float[20];
        int central = 0;
        for (int y = 0; y < height; y++) {
            for (int x = 0; x < width; x++) {
                if (!mask[y * width + x]) continue;
                float nx = (x - cx) / Math.max(1f, width * 0.5f);
                float ny = (y - cy) / Math.max(1f, height * 0.5f);
                float radius = (float) Math.sqrt(nx * nx + ny * ny);
                double angle = Math.atan2(ny, nx) + Math.PI;
                int bin = Math.min(bins.length - 1, (int) (angle / (2 * Math.PI) * bins.length));
                bins[bin]++;
                radialMax[bin] = Math.max(radialMax[bin], radius);
                if (radius < 0.38f) central++;
            }
        }
        int covered = 0;
        float mean = 0;
        for (int i = 0; i < bins.length; i++) {
            if (bins[i] > 0 && radialMax[i] > 0.48f) { covered++; mean += radialMax[i]; }
        }
        if (covered > 0) mean /= covered;
        float deviation = 0;
        if (covered > 0) {
            for (int i = 0; i < bins.length; i++) {
                if (bins[i] > 0 && radialMax[i] > 0.48f) deviation += Math.abs(radialMax[i] - mean);
            }
            deviation /= covered;
        }
        float coverage = covered / (float) bins.length;
        float centerRatio = central / (float) Math.max(1, count);
        float aspect = Math.min(width, height) / (float) Math.max(width, height);
        int holePixels = enclosedWhitePixels(mask, width, height);
        float holeRatio = holePixels / (float) Math.max(1, width * height);
        boolean closed = holeRatio >= 0.012f
                || (coverage >= 0.95f && centerRatio < 0.08f && deviation < 0.17f && aspect > 0.68f);
        float score = coverage * 0.42f + aspect * 0.16f
                + (centerRatio < 0.22f ? 0.10f : 0f)
                + (deviation < 0.27f ? 0.08f : 0f)
                + (closed ? 0.34f : 0f);
        if (!closed) score = Math.min(score, 0.58f);
        return new CircleEvidence(clamp(score, 0f, 1f));
    }

    private static int enclosedWhitePixels(boolean[] mask, int width, int height) {
        boolean[] outside = new boolean[mask.length];
        int[] queue = new int[mask.length];
        int head = 0;
        int tail = 0;
        for (int x = 0; x < width; x++) {
            int top = x;
            int bottom = (height - 1) * width + x;
            if (!mask[top] && !outside[top]) { outside[top] = true; queue[tail++] = top; }
            if (!mask[bottom] && !outside[bottom]) { outside[bottom] = true; queue[tail++] = bottom; }
        }
        for (int y = 0; y < height; y++) {
            int left = y * width;
            int right = left + width - 1;
            if (!mask[left] && !outside[left]) { outside[left] = true; queue[tail++] = left; }
            if (!mask[right] && !outside[right]) { outside[right] = true; queue[tail++] = right; }
        }
        while (head < tail) {
            int index = queue[head++];
            int x = index % width;
            int y = index / width;
            if (x > 0) tail = enqueueWhite(mask, outside, queue, tail, index - 1);
            if (x + 1 < width) tail = enqueueWhite(mask, outside, queue, tail, index + 1);
            if (y > 0) tail = enqueueWhite(mask, outside, queue, tail, index - width);
            if (y + 1 < height) tail = enqueueWhite(mask, outside, queue, tail, index + width);
        }
        int holes = 0;
        for (int i = 0; i < mask.length; i++) if (!mask[i] && !outside[i]) holes++;
        return holes;
    }

    private static int enqueueWhite(boolean[] mask, boolean[] outside, int[] queue, int tail, int index) {
        if (!mask[index] && !outside[index]) {
            outside[index] = true;
            queue[tail++] = index;
        }
        return tail;
    }

    private static void detectQuestionMarkPairs(List<Component> components, Evidence evidence) {
        for (int i = 0; i < components.size(); i++) {
            Component upper = components.get(i);
            for (int j = 0; j < components.size(); j++) {
                if (i == j) continue;
                Component dot = components.get(j);
                if (dot.centerY() <= upper.centerY()) continue;
                float horizontalDistance = Math.abs(dot.centerX() - upper.centerX());
                float gap = dot.minY - upper.maxY;
                boolean sizeRelation = dot.count < upper.count * 0.42f
                        && dot.boxWidth() < upper.boxWidth() * 0.70f
                        && dot.boxHeight() < upper.boxHeight() * 0.55f;
                boolean positioned = horizontalDistance < Math.max(6f, upper.boxWidth() * 0.40f)
                        && gap >= 0 && gap < Math.max(14f, upper.boxHeight() * 0.90f);
                if (sizeRelation && positioned && (upper.hasColor || dot.hasColor)) {
                    evidence.questionMark = true;
                    evidence.questionScore = 0.78f;
                    return;
                }
            }
        }
    }

    private static float diagonalContinuity(boolean[] mask, int width, int height, boolean down) {
        float best = 0f;
        int maxOffset = Math.max(1, Math.min(width, height) / 45);
        for (int offset = 1; offset <= Math.min(4, maxOffset + 1); offset++) {
            float value = down
                    ? directionContinuity(mask, width, height, offset, offset)
                    : directionContinuity(mask, width, height, offset, -offset);
            best = Math.max(best, value);
        }
        return best;
    }

    private static float directionContinuity(boolean[] mask, int width, int height, int dx, int dy) {
        int pairs = 0;
        int points = 0;
        for (int y = 0; y < height; y++) {
            for (int x = 0; x < width; x++) {
                if (!mask[y * width + x]) continue;
                points++;
                int nx = x + dx;
                int ny = y + dy;
                if (nx >= 0 && nx < width && ny >= 0 && ny < height && mask[ny * width + nx]) pairs++;
            }
        }
        return pairs / (float) Math.max(1, points);
    }

    private static float quadrantDensity(
            boolean[] mask, int width, int height,
            float left, float right, float top, float bottom) {
        int x1 = clamp(Math.round(left * width), 0, width);
        int x2 = clamp(Math.round(right * width), x1, width);
        int y1 = clamp(Math.round(top * height), 0, height);
        int y2 = clamp(Math.round(bottom * height), y1, height);
        int count = 0;
        for (int y = y1; y < y2; y++) {
            for (int x = x1; x < x2; x++) if (mask[y * width + x]) count++;
        }
        return count / (float) Math.max(1, (x2 - x1) * (y2 - y1));
    }

    private static boolean[] removeIsolated(boolean[] source, int width, int height) {
        boolean[] result = new boolean[source.length];
        for (int y = 1; y < height - 1; y++) {
            for (int x = 1; x < width - 1; x++) {
                int index = y * width + x;
                if (!source[index]) continue;
                int neighbours = 0;
                for (int oy = -1; oy <= 1; oy++) {
                    for (int ox = -1; ox <= 1; ox++) {
                        if ((ox != 0 || oy != 0) && source[index + oy * width + ox]) neighbours++;
                    }
                }
                if (neighbours >= 1) result[index] = true;
            }
        }
        return result;
    }

    private static boolean[] bridgeOnePixelGaps(boolean[] source, int width, int height) {
        boolean[] result = source.clone();
        for (int y = 2; y < height - 2; y++) {
            for (int x = 2; x < width - 2; x++) {
                int index = y * width + x;
                if (source[index]) continue;
                boolean horizontal = source[index - 1] && source[index + 1];
                boolean vertical = source[index - width] && source[index + width];
                boolean diagA = source[index - width - 1] && source[index + width + 1];
                boolean diagB = source[index - width + 1] && source[index + width - 1];
                if (horizontal || vertical || diagA || diagB) result[index] = true;
            }
        }
        return result;
    }

    private static ArrayList<Component> components(boolean[] mask, boolean[] colored, int width, int height) {
        boolean[] visited = new boolean[mask.length];
        int[] queue = new int[mask.length];
        ArrayList<Component> result = new ArrayList<>();
        for (int start = 0; start < mask.length; start++) {
            if (!mask[start] || visited[start]) continue;
            int head = 0, tail = 0;
            queue[tail++] = start;
            visited[start] = true;
            Component component = new Component(width, height);
            while (head < tail) {
                int index = queue[head++];
                int x = index % width;
                int y = index / width;
                component.add(index, x, y, colored[index]);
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
            result.add(component);
        }
        return result;
    }

    private static Project.Decision noMark(Project.Decision decision, float confidence, String reason) {
        decision.correct = true;
        decision.confidence = confidence;
        decision.review = confidence < 0.68f;
        decision.reason = reason;
        return decision;
    }

    private static Project.Decision wrong(Project.Decision decision, float confidence, String reason) {
        decision.correct = false;
        decision.confidence = clamp(confidence, 0.58f, 0.97f);
        decision.review = decision.confidence < 0.70f;
        decision.reason = reason;
        return decision;
    }

    private static int clamp(int value, int minimum, int maximum) {
        return Math.max(minimum, Math.min(maximum, value));
    }

    private static float clamp(float value, float minimum, float maximum) {
        return Math.max(minimum, Math.min(maximum, value));
    }

    private static final class Component {
        final IntList points = new IntList();
        int minX;
        int minY;
        int maxX;
        int maxY;
        int count;
        int colorCount;
        boolean hasColor;

        Component(int width, int height) {
            minX = width;
            minY = height;
        }

        void add(int index, int x, int y, boolean color) {
            points.add(index);
            count++;
            minX = Math.min(minX, x); maxX = Math.max(maxX, x);
            minY = Math.min(minY, y); maxY = Math.max(maxY, y);
            if (color) colorCount++;
            hasColor = colorCount >= Math.max(2, count / 12);
        }

        int boxWidth() { return maxX - minX + 1; }
        int boxHeight() { return maxY - minY + 1; }
        float centerX() { return (minX + maxX) * 0.5f; }
        float centerY() { return (minY + maxY) * 0.5f; }
    }

    private static final class IntList {
        int[] values = new int[64];
        int size;

        void add(int value) {
            if (size == values.length) {
                int[] bigger = new int[values.length * 2];
                System.arraycopy(values, 0, bigger, 0, values.length);
                values = bigger;
            }
            values[size++] = value;
        }
    }

    private static final class Evidence {
        boolean tick;
        boolean cross;
        boolean circle;
        boolean questionMark;
        boolean halfTick;
        boolean slash;
        boolean positiveAnnotation;
        boolean unknownProminent;
        float tickScore;
        float crossScore;
        float circleScore;
        float questionScore;
        float halfTickScore;
        float slashScore;

        boolean recognized() {
            return tick || cross || circle || questionMark || halfTick || slash;
        }

        void merge(Evidence other) {
            tick |= other.tick;
            cross |= other.cross;
            circle |= other.circle;
            questionMark |= other.questionMark;
            halfTick |= other.halfTick;
            slash |= other.slash;
            positiveAnnotation |= other.positiveAnnotation;
            unknownProminent |= other.unknownProminent;
            tickScore = Math.max(tickScore, other.tickScore);
            crossScore = Math.max(crossScore, other.crossScore);
            circleScore = Math.max(circleScore, other.circleScore);
            questionScore = Math.max(questionScore, other.questionScore);
            halfTickScore = Math.max(halfTickScore, other.halfTickScore);
            slashScore = Math.max(slashScore, other.slashScore);
        }
    }

    private static final class TickEvidence {
        final boolean complete;
        final boolean oneArm;
        final float score;
        TickEvidence(boolean complete, boolean oneArm, float score) {
            this.complete = complete;
            this.oneArm = oneArm;
            this.score = score;
        }
    }

    private static final class CircleEvidence {
        final float score;
        CircleEvidence(float score) { this.score = score; }
    }
}
