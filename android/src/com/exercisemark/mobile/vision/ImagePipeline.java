package com.exercisemark.mobile.vision;

import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.Paint;

import com.exercisemark.mobile.model.Project;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.util.ArrayDeque;
import java.util.Arrays;

/** Pure local page correction and lightweight template alignment. */
public final class ImagePipeline {
    public static final int WORKING_WIDTH = 1200;
    private static final int EDGE_WIDTH = 160;

    private ImagePipeline() { }

    public static final class Reference implements AutoCloseable {
        public final Bitmap bitmap;
        final byte[] edges;
        final int edgeWidth;
        final int edgeHeight;
        public final float cornerConfidence;

        Reference(Bitmap bitmap, float cornerConfidence) {
            this.bitmap = bitmap;
            this.cornerConfidence = cornerConfidence;
            this.edgeWidth = EDGE_WIDTH;
            this.edgeHeight = Math.max(80, Math.round(EDGE_WIDTH * bitmap.getHeight() / (float) bitmap.getWidth()));
            this.edges = createEdgeThumbnail(bitmap, edgeWidth, edgeHeight);
        }

        @Override
        public void close() {
            if (!bitmap.isRecycled()) bitmap.recycle();
        }
    }

    public static final class Alignment implements AutoCloseable {
        public final Bitmap bitmap;
        public final float cornerConfidence;
        public final float alignmentConfidence;
        public final boolean usedPageCorners;
        public final float rotationDegrees;

        Alignment(Bitmap bitmap, RectifyResult rectified, AffineCandidate affine) {
            this.bitmap = bitmap;
            this.cornerConfidence = rectified.confidence;
            this.alignmentConfidence = affine.confidence;
            this.usedPageCorners = rectified.usedCorners;
            this.rotationDegrees = affine.angle;
        }

        public String warning() {
            if (cornerConfidence < 0.42f) return "纸张四角不够清楚，请优先复核";
            if (alignmentConfidence < 0.42f) return "与首张练习对齐置信度较低，请复核";
            return "";
        }

        @Override
        public void close() {
            if (!bitmap.isRecycled()) bitmap.recycle();
        }
    }

    public static Reference createReference(Bitmap raw) {
        RectifyResult result = rectify(raw, WORKING_WIDTH, 0);
        return new Reference(result.bitmap, result.confidence);
    }

    public static Alignment align(Bitmap raw, Reference reference) {
        RectifyResult rectified = rectify(raw, reference.bitmap.getWidth(), reference.bitmap.getHeight());
        byte[] candidateEdges = createEdgeThumbnail(rectified.bitmap, reference.edgeWidth, reference.edgeHeight);
        AffineCandidate best = findBestAffine(reference.edges, candidateEdges, reference.edgeWidth, reference.edgeHeight);
        if (Math.abs(best.angle) < 0.05f && Math.abs(best.scale - 1f) < 0.002f
                && Math.abs(best.dx) < 0.1f && Math.abs(best.dy) < 0.1f) {
            return new Alignment(rectified.bitmap, rectified, best);
        }
        Bitmap aligned = applyAffine(rectified.bitmap, best, reference.edgeWidth, reference.edgeHeight);
        rectified.bitmap.recycle();
        return new Alignment(aligned, rectified, best);
    }

    public static void saveReviewPreview(Bitmap aligned, File target) throws IOException {
        File parent = target.getParentFile();
        if (parent != null) {
            //noinspection ResultOfMethodCallIgnored
            parent.mkdirs();
        }
        int width = Math.min(620, aligned.getWidth());
        int height = Math.max(1, Math.round(width * aligned.getHeight() / (float) aligned.getWidth()));
        Bitmap preview = width == aligned.getWidth()
                ? aligned
                : Bitmap.createScaledBitmap(aligned, width, height, true);
        try (FileOutputStream output = new FileOutputStream(target, false)) {
            if (!preview.compress(Bitmap.CompressFormat.JPEG, 62, output)) {
                throw new IOException("复核预览保存失败");
            }
        } finally {
            if (preview != aligned) preview.recycle();
        }
    }

    public static Bitmap loadQuestionPreview(File previewFile, Project.QuestionRegion region, int targetWidth) {
        Bitmap page = BitmapFactory.decodeFile(previewFile.getAbsolutePath());
        if (page == null) return null;
        int left = clamp(Math.round(region.left * page.getWidth()), 0, page.getWidth() - 1);
        int top = clamp(Math.round(region.top * page.getHeight()), 0, page.getHeight() - 1);
        int right = clamp(Math.round(region.right * page.getWidth()), left + 1, page.getWidth());
        int bottom = clamp(Math.round(region.bottom * page.getHeight()), top + 1, page.getHeight());
        Bitmap crop = Bitmap.createBitmap(page, left, top, right - left, bottom - top);
        page.recycle();
        int width = Math.max(80, targetWidth);
        if (crop.getWidth() <= width) return crop;
        int height = Math.max(48, Math.round(width * crop.getHeight() / (float) crop.getWidth()));
        Bitmap scaled = Bitmap.createScaledBitmap(crop, width, height, true);
        crop.recycle();
        return scaled;
    }

    private static RectifyResult rectify(Bitmap raw, int targetWidth, int targetHeight) {
        CornerResult corners = detectPageCorners(raw);
        float topWidth = distance(corners.x[0], corners.y[0], corners.x[1], corners.y[1]);
        float bottomWidth = distance(corners.x[3], corners.y[3], corners.x[2], corners.y[2]);
        float leftHeight = distance(corners.x[0], corners.y[0], corners.x[3], corners.y[3]);
        float rightHeight = distance(corners.x[1], corners.y[1], corners.x[2], corners.y[2]);
        float ratio = (leftHeight + rightHeight) / Math.max(2f, topWidth + bottomWidth);
        ratio = clamp(ratio, 1.20f, 1.78f);
        int outWidth = Math.max(640, targetWidth);
        int outHeight = targetHeight > 0 ? targetHeight : Math.round(outWidth * ratio);

        float[] source = new float[]{
                corners.x[0], corners.y[0],
                corners.x[1], corners.y[1],
                corners.x[2], corners.y[2],
                corners.x[3], corners.y[3]
        };
        float[] destination = new float[]{
                0f, 0f,
                outWidth, 0f,
                outWidth, outHeight,
                0f, outHeight
        };
        Matrix matrix = new Matrix();
        boolean mapped = matrix.setPolyToPoly(source, 0, destination, 0, 4);
        Bitmap output = Bitmap.createBitmap(outWidth, outHeight, Bitmap.Config.ARGB_8888);
        output.eraseColor(Color.WHITE);
        Canvas canvas = new Canvas(output);
        Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG | Paint.DITHER_FLAG);
        if (mapped) canvas.drawBitmap(raw, matrix, paint);
        else {
            Matrix fallback = new Matrix();
            fallback.setScale(outWidth / (float) raw.getWidth(), outHeight / (float) raw.getHeight());
            canvas.drawBitmap(raw, fallback, paint);
        }
        return new RectifyResult(output, corners.confidence, corners.usedCorners);
    }

    private static CornerResult detectPageCorners(Bitmap source) {
        int longest = Math.max(source.getWidth(), source.getHeight());
        float scale = Math.min(1f, 420f / longest);
        int width = Math.max(80, Math.round(source.getWidth() * scale));
        int height = Math.max(80, Math.round(source.getHeight() * scale));
        Bitmap small = Bitmap.createScaledBitmap(source, width, height, true);
        int[] pixels = new int[width * height];
        small.getPixels(pixels, 0, width, 0, 0, width, height);
        if (small != source) small.recycle();

        int borderSum = 0;
        int borderCount = 0;
        int border = Math.max(2, Math.min(width, height) / 35);
        for (int y = 0; y < height; y++) {
            for (int x = 0; x < width; x++) {
                if (x < border || x >= width - border || y < border || y >= height - border) {
                    borderSum += luminance(pixels[y * width + x]);
                    borderCount++;
                }
            }
        }
        int centerSum = 0;
        int centerCount = 0;
        for (int y = height / 4; y < height * 3 / 4; y += 2) {
            for (int x = width / 4; x < width * 3 / 4; x += 2) {
                centerSum += luminance(pixels[y * width + x]);
                centerCount++;
            }
        }
        int borderLum = borderCount == 0 ? 220 : borderSum / borderCount;
        int centerLum = centerCount == 0 ? 230 : centerSum / centerCount;

        // A scan whose white page already fills the frame needs no boundary search.
        if (borderLum > 218 && Math.abs(centerLum - borderLum) < 24) {
            return CornerResult.full(source.getWidth(), source.getHeight(), 0.82f);
        }

        int threshold = clamp((borderLum + centerLum) / 2, 145, 232);
        boolean[] pageMask = new boolean[pixels.length];
        for (int i = 0; i < pixels.length; i++) {
            int color = pixels[i];
            int max = Math.max(Color.red(color), Math.max(Color.green(color), Color.blue(color)));
            int min = Math.min(Color.red(color), Math.min(Color.green(color), Color.blue(color)));
            int saturation = max - min;
            pageMask[i] = luminance(color) >= threshold && saturation < 82;
        }
        Component largest = largestComponent(pageMask, width, height);
        if (largest == null || largest.count < width * height * 0.30f) {
            return CornerResult.full(source.getWidth(), source.getHeight(), 0.34f);
        }

        float areaRatio = largest.count / (float) (width * height);
        if (areaRatio > 0.88f && largest.touches >= 3) {
            return CornerResult.full(source.getWidth(), source.getHeight(), 0.75f);
        }
        float[] xs = new float[]{largest.tlX, largest.trX, largest.brX, largest.blX};
        float[] ys = new float[]{largest.tlY, largest.trY, largest.brY, largest.blY};
        float polygonArea = polygonArea(xs, ys);
        float imageArea = width * height;
        boolean valid = polygonArea > imageArea * 0.28f
                && distance(xs[0], ys[0], xs[1], ys[1]) > width * 0.35f
                && distance(xs[0], ys[0], xs[3], ys[3]) > height * 0.35f;
        if (!valid) return CornerResult.full(source.getWidth(), source.getHeight(), 0.32f);
        float inverse = 1f / scale;
        for (int i = 0; i < 4; i++) {
            xs[i] *= inverse;
            ys[i] *= inverse;
        }
        float confidence = clamp(0.38f + areaRatio * 0.55f, 0.38f, 0.94f);
        return new CornerResult(xs, ys, confidence, true);
    }

    private static Component largestComponent(boolean[] mask, int width, int height) {
        boolean[] visited = new boolean[mask.length];
        int[] queue = new int[mask.length];
        Component largest = null;
        for (int start = 0; start < mask.length; start++) {
            if (!mask[start] || visited[start]) continue;
            int head = 0;
            int tail = 0;
            queue[tail++] = start;
            visited[start] = true;
            Component component = new Component();
            while (head < tail) {
                int index = queue[head++];
                int x = index % width;
                int y = index / width;
                component.add(x, y, width, height);
                for (int oy = -1; oy <= 1; oy++) {
                    int ny = y + oy;
                    if (ny < 0 || ny >= height) continue;
                    for (int ox = -1; ox <= 1; ox++) {
                        if (ox == 0 && oy == 0) continue;
                        int nx = x + ox;
                        if (nx < 0 || nx >= width) continue;
                        int neighbour = ny * width + nx;
                        if (mask[neighbour] && !visited[neighbour]) {
                            visited[neighbour] = true;
                            queue[tail++] = neighbour;
                        }
                    }
                }
            }
            if (largest == null || component.count > largest.count) largest = component;
        }
        return largest;
    }

    private static byte[] createEdgeThumbnail(Bitmap source, int width, int height) {
        Bitmap small = Bitmap.createScaledBitmap(source, width, height, true);
        int[] pixels = new int[width * height];
        small.getPixels(pixels, 0, width, 0, 0, width, height);
        if (small != source) small.recycle();
        byte[] gray = new byte[pixels.length];
        for (int i = 0; i < pixels.length; i++) gray[i] = (byte) luminance(pixels[i]);
        byte[] edge = new byte[pixels.length];
        for (int y = 1; y < height - 1; y++) {
            int row = y * width;
            for (int x = 1; x < width - 1; x++) {
                int gx = (gray[row + x + 1] & 0xff) - (gray[row + x - 1] & 0xff);
                int gy = (gray[row + width + x] & 0xff) - (gray[row - width + x] & 0xff);
                edge[row + x] = (byte) Math.min(255, Math.abs(gx) + Math.abs(gy));
            }
        }
        return edge;
    }

    private static AffineCandidate findBestAffine(byte[] reference, byte[] candidate, int width, int height) {
        AffineCandidate best = new AffineCandidate(0f, 1f, 0f, 0f, Float.MAX_VALUE, 0f);
        float[] angles = new float[]{-2f, -1f, 0f, 1f, 2f};
        float[] scales = new float[]{0.98f, 1f, 1.02f};
        float[] shifts = new float[]{-4f, 0f, 4f};
        for (float angle : angles) {
            double radians = Math.toRadians(angle);
            float cos = (float) Math.cos(radians);
            float sin = (float) Math.sin(radians);
            for (float scale : scales) {
                for (float dy : shifts) {
                    for (float dx : shifts) {
                        float score = alignmentScore(reference, candidate, width, height, angle, scale, dx, dy, cos, sin);
                        if (score < best.score) {
                            float confidence = clamp(1f - score / 92f, 0f, 1f);
                            best = new AffineCandidate(angle, scale, dx, dy, score, confidence);
                        }
                    }
                }
            }
        }
        return best;
    }

    private static float alignmentScore(
            byte[] reference, byte[] candidate, int width, int height,
            float angle, float scale, float dx, float dy, float cos, float sin) {
        float centerX = (width - 1) * 0.5f;
        float centerY = (height - 1) * 0.5f;
        double sum = 0;
        int count = 0;
        for (int y = 6; y < height - 6; y += 2) {
            for (int x = 6; x < width - 6; x += 2) {
                float tx = x - centerX - dx;
                float ty = y - centerY - dy;
                float sourceX = (cos * tx + sin * ty) / scale + centerX;
                float sourceY = (-sin * tx + cos * ty) / scale + centerY;
                int sx = Math.round(sourceX);
                int sy = Math.round(sourceY);
                if (sx < 1 || sy < 1 || sx >= width - 1 || sy >= height - 1) continue;
                int a = reference[y * width + x] & 0xff;
                int b = candidate[sy * width + sx] & 0xff;
                if (a < 14 && b < 14) continue;
                sum += Math.abs(a - b) + (a > 28 && b > 28 ? 0 : 10);
                count++;
            }
        }
        if (count < 80) return 90f;
        return (float) (sum / count);
    }

    private static Bitmap applyAffine(Bitmap source, AffineCandidate affine, int edgeWidth, int edgeHeight) {
        float factorX = source.getWidth() / (float) edgeWidth;
        float factorY = source.getHeight() / (float) edgeHeight;
        float dx = affine.dx * factorX;
        float dy = affine.dy * factorY;
        float cx = source.getWidth() * 0.5f;
        float cy = source.getHeight() * 0.5f;
        double radians = Math.toRadians(affine.angle);
        float cos = (float) Math.cos(radians) * affine.scale;
        float sin = (float) Math.sin(radians) * affine.scale;
        float[] values = new float[]{
                cos, -sin, cx + dx - cos * cx + sin * cy,
                sin, cos, cy + dy - sin * cx - cos * cy,
                0f, 0f, 1f
        };
        Matrix matrix = new Matrix();
        matrix.setValues(values);
        Bitmap output = Bitmap.createBitmap(source.getWidth(), source.getHeight(), Bitmap.Config.ARGB_8888);
        output.eraseColor(Color.WHITE);
        Canvas canvas = new Canvas(output);
        Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG | Paint.DITHER_FLAG);
        canvas.drawBitmap(source, matrix, paint);
        return output;
    }

    public static final class BatchBaseline {
        public final int width;
        public final int height;
        private final byte[] lightest;
        private final byte[] second;
        private final byte[] third;
        private final byte[] redVotes;
        private final byte[] blueVotes;
        private int count;

        public BatchBaseline(int referenceWidth, int referenceHeight) {
            // Keep enough spatial detail for thin printed rules; a coarser baseline makes
            // stable black text look like newly added ballpoint ink after resampling.
            width = 720;
            height = Math.max(160, Math.round(width * referenceHeight / (float) referenceWidth));
            lightest = new byte[width * height];
            second = new byte[width * height];
            third = new byte[width * height];
            redVotes = new byte[width * height];
            blueVotes = new byte[width * height];
        }

        public void add(Bitmap aligned) {
            int[] source = new int[aligned.getWidth() * aligned.getHeight()];
            aligned.getPixels(source, 0, aligned.getWidth(), 0, 0, aligned.getWidth(), aligned.getHeight());
            addPixels(source, aligned.getWidth(), aligned.getHeight());
        }

        /** Host-testable baseline update used by the deterministic 150-page smoke test. */
        public void addPixels(int[] source, int sourceWidth, int sourceHeight) {
            for (int i = 0; i < lightest.length; i++) {
                int x = i % width;
                int y = i / width;
                int sourceX = Math.min(sourceWidth - 1, Math.round(x * (sourceWidth - 1f) / Math.max(1, width - 1)));
                int sourceY = Math.min(sourceHeight - 1, Math.round(y * (sourceHeight - 1f) / Math.max(1, height - 1)));
                int color = source[sourceY * sourceWidth + sourceX];
                int lum = luminance(color);
                int a = lightest[i] & 0xff;
                int b = second[i] & 0xff;
                int c = third[i] & 0xff;
                if (lum >= a) {
                    third[i] = (byte) b;
                    second[i] = (byte) a;
                    lightest[i] = (byte) lum;
                } else if (lum >= b) {
                    third[i] = (byte) b;
                    second[i] = (byte) lum;
                } else if (lum > c) {
                    third[i] = (byte) lum;
                }
                if (isRedInk(color) && (redVotes[i] & 0xff) < 255) redVotes[i]++;
                if (isBlueInk(color) && (blueVotes[i] & 0xff) < 255) blueVotes[i]++;
            }
            count++;
        }

        public int count() {
            return count;
        }

        public int paperLuminance(int fullX, int fullY, int fullWidth, int fullHeight) {
            int x = clamp(Math.round(fullX * (width - 1f) / Math.max(1, fullWidth - 1)), 0, width - 1);
            int y = clamp(Math.round(fullY * (height - 1f) / Math.max(1, fullHeight - 1)), 0, height - 1);
            int darkestStable = 255;
            for (int oy = -1; oy <= 1; oy++) {
                int ny = clamp(y + oy, 0, height - 1);
                for (int ox = -1; ox <= 1; ox++) {
                    int nx = clamp(x + ox, 0, width - 1);
                    int index = ny * width + nx;
                    int value;
                    if (count <= 1) value = lightest[index] & 0xff;
                    else if (count == 2) value = ((lightest[index] & 0xff) + (second[index] & 0xff)) / 2;
                    else value = ((lightest[index] & 0xff) + (second[index] & 0xff) + (third[index] & 0xff)) / 3;
                    darkestStable = Math.min(darkestStable, value);
                }
            }
            return darkestStable;
        }

        public boolean stablePrintedColor(int fullX, int fullY, int fullWidth, int fullHeight, boolean red) {
            if (count < 6) return false;
            int x = clamp(Math.round(fullX * (width - 1f) / Math.max(1, fullWidth - 1)), 0, width - 1);
            int y = clamp(Math.round(fullY * (height - 1f) / Math.max(1, fullHeight - 1)), 0, height - 1);
            byte[] voteMap = red ? redVotes : blueVotes;
            int votes = 0;
            for (int oy = -2; oy <= 2; oy++) {
                int ny = clamp(y + oy, 0, height - 1);
                for (int ox = -2; ox <= 2; ox++) {
                    int nx = clamp(x + ox, 0, width - 1);
                    votes = Math.max(votes, voteMap[ny * width + nx] & 0xff);
                }
            }
            return votes >= Math.ceil(count * 0.94);
        }
    }

    public static boolean isRedInk(int color) {
        int r = (color >>> 16) & 0xff;
        int g = (color >>> 8) & 0xff;
        int b = color & 0xff;
        int max = Math.max(r, Math.max(g, b));
        int min = Math.min(r, Math.min(g, b));
        return r >= 82 && r - g >= 22 && r - b >= 14 && max - min >= 28;
    }

    public static boolean isBlueInk(int color) {
        int r = (color >>> 16) & 0xff;
        int g = (color >>> 8) & 0xff;
        int b = color & 0xff;
        int max = Math.max(r, Math.max(g, b));
        int min = Math.min(r, Math.min(g, b));
        return b >= 72 && b - r >= 20 && b - g >= 7 && max - min >= 24;
    }

    public static int luminance(int color) {
        int r = (color >>> 16) & 0xff;
        int g = (color >>> 8) & 0xff;
        int b = color & 0xff;
        return (r * 77 + g * 150 + b * 29) >> 8;
    }

    private static float polygonArea(float[] x, float[] y) {
        float sum = 0;
        for (int i = 0; i < 4; i++) {
            int j = (i + 1) % 4;
            sum += x[i] * y[j] - x[j] * y[i];
        }
        return Math.abs(sum) * 0.5f;
    }

    private static float distance(float x1, float y1, float x2, float y2) {
        float dx = x2 - x1;
        float dy = y2 - y1;
        return (float) Math.sqrt(dx * dx + dy * dy);
    }

    private static int clamp(int value, int minimum, int maximum) {
        return Math.max(minimum, Math.min(maximum, value));
    }

    private static float clamp(float value, float minimum, float maximum) {
        return Math.max(minimum, Math.min(maximum, value));
    }

    private static final class RectifyResult {
        final Bitmap bitmap;
        final float confidence;
        final boolean usedCorners;

        RectifyResult(Bitmap bitmap, float confidence, boolean usedCorners) {
            this.bitmap = bitmap;
            this.confidence = confidence;
            this.usedCorners = usedCorners;
        }
    }

    private static final class CornerResult {
        final float[] x;
        final float[] y;
        final float confidence;
        final boolean usedCorners;

        CornerResult(float[] x, float[] y, float confidence, boolean usedCorners) {
            this.x = x;
            this.y = y;
            this.confidence = confidence;
            this.usedCorners = usedCorners;
        }

        static CornerResult full(int width, int height, float confidence) {
            return new CornerResult(
                    new float[]{0f, width - 1f, width - 1f, 0f},
                    new float[]{0f, 0f, height - 1f, height - 1f},
                    confidence, false);
        }
    }

    private static final class Component {
        int count;
        int touches;
        int tlScore = Integer.MAX_VALUE;
        int trScore = Integer.MIN_VALUE;
        int brScore = Integer.MIN_VALUE;
        int blScore = Integer.MAX_VALUE;
        int tlX, tlY, trX, trY, brX, brY, blX, blY;
        boolean left, right, top, bottom;

        void add(int x, int y, int width, int height) {
            count++;
            int tl = x + y;
            int tr = x - y;
            if (tl < tlScore) { tlScore = tl; tlX = x; tlY = y; }
            if (tr > trScore) { trScore = tr; trX = x; trY = y; }
            if (tl > brScore) { brScore = tl; brX = x; brY = y; }
            if (tr < blScore) { blScore = tr; blX = x; blY = y; }
            if (x == 0 && !left) { left = true; touches++; }
            if (x == width - 1 && !right) { right = true; touches++; }
            if (y == 0 && !top) { top = true; touches++; }
            if (y == height - 1 && !bottom) { bottom = true; touches++; }
        }
    }

    private static final class AffineCandidate {
        final float angle;
        final float scale;
        final float dx;
        final float dy;
        final float score;
        final float confidence;

        AffineCandidate(float angle, float scale, float dx, float dy, float score, float confidence) {
            this.angle = angle;
            this.scale = scale;
            this.dx = dx;
            this.dy = dy;
            this.score = score;
            this.confidence = confidence;
        }
    }
}
