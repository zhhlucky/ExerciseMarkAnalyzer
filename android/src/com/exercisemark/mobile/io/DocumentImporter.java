package com.exercisemark.mobile.io;

import android.content.ContentResolver;
import android.content.Context;
import android.content.Intent;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.pdf.PdfRenderer;
import android.media.ExifInterface;
import android.net.Uri;
import android.os.ParcelFileDescriptor;
import android.provider.OpenableColumns;

import com.exercisemark.mobile.model.Project;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileNotFoundException;
import java.io.IOException;
import java.io.InputStream;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/** Storage Access Framework importer. Gallery originals stay in place. */
public final class DocumentImporter {
    private DocumentImporter() { }

    public interface ProgressListener {
        void onProgress(int completed, int total, String message);
    }

    public static final class ImportResult {
        public final ArrayList<Project.PageItem> pages = new ArrayList<>();
        public final ArrayList<String> warnings = new ArrayList<>();
    }

    public static ImportResult inspectUris(
            Context context,
            List<Uri> uris,
            int existingCount,
            int grantFlags,
            ProgressListener progress) throws IOException {
        ImportResult result = new ImportResult();
        ContentResolver resolver = context.getContentResolver();
        int total = uris.size();
        for (int index = 0; index < uris.size(); index++) {
            Uri uri = uris.get(index);
            if (progress != null) progress.onProgress(index, total, "正在读取 " + (index + 1) + " / " + total);
            try {
                int takeFlags = grantFlags & (Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
                if (takeFlags != 0 && "content".equalsIgnoreCase(uri.getScheme())) {
                    resolver.takePersistableUriPermission(uri, takeFlags);
                }
            } catch (Exception ignored) {
                // Some gallery providers grant only a temporary read URI. It still works for this session.
            }

            String name = displayName(resolver, uri);
            String mime = resolver.getType(uri);
            boolean pdf = "application/pdf".equalsIgnoreCase(mime)
                    || name.toLowerCase(Locale.ROOT).endsWith(".pdf");
            if (pdf) {
                int pageCount;
                try (ParcelFileDescriptor descriptor = resolver.openFileDescriptor(uri, "r")) {
                    if (descriptor == null) throw new IOException("无法打开 PDF：" + name);
                    try (PdfRenderer renderer = new PdfRenderer(descriptor)) {
                        pageCount = renderer.getPageCount();
                    }
                }
                for (int pageIndex = 0; pageIndex < pageCount; pageIndex++) {
                    if (existingCount + result.pages.size() >= Project.MAX_PAGES) {
                        result.warnings.add("已达到 150 页上限，其余 PDF 页面未加入。");
                        break;
                    }
                    Project.PageItem page = new Project.PageItem();
                    page.sourceUri = uri.toString();
                    page.pdfPageIndex = pageIndex;
                    page.order = existingCount + result.pages.size();
                    page.displayName = name + " · 第" + (pageIndex + 1) + "页";
                    page.studentName = stripExtension(name) + "-" + (pageIndex + 1);
                    result.pages.add(page);
                }
            } else {
                if (existingCount + result.pages.size() >= Project.MAX_PAGES) {
                    result.warnings.add("已达到 150 张上限，其余图片未加入。");
                    break;
                }
                validateImage(context, uri, name);
                Project.PageItem page = new Project.PageItem();
                page.sourceUri = uri.toString();
                page.order = existingCount + result.pages.size();
                page.displayName = name;
                page.studentName = stripExtension(name);
                result.pages.add(page);
            }
        }
        if (progress != null) progress.onProgress(total, total, "导入完成");
        return result;
    }

    public static Project.PageItem fromCamera(File file, int order) throws IOException {
        if (file == null || !file.isFile() || file.length() < 512) {
            throw new IOException("没有取得有效照片");
        }
        BitmapFactory.Options bounds = new BitmapFactory.Options();
        bounds.inJustDecodeBounds = true;
        BitmapFactory.decodeFile(file.getAbsolutePath(), bounds);
        if (bounds.outWidth <= 0 || bounds.outHeight <= 0) {
            throw new IOException("相机返回的照片无法读取");
        }
        Project.PageItem page = new Project.PageItem();
        page.localPath = file.getAbsolutePath();
        page.displayName = file.getName();
        page.studentName = "学生" + (order + 1);
        page.order = order;
        return page;
    }

    /** Decodes a page to at most maxLongSide pixels and normalizes it to portrait. */
    public static Bitmap loadPage(Context context, Project.PageItem page, int maxLongSide) throws IOException {
        Bitmap bitmap;
        int orientation = ExifInterface.ORIENTATION_NORMAL;
        if (page.isPdfPage()) {
            bitmap = renderPdfPage(context, page, maxLongSide);
        } else {
            ImageOpenResult decoded = decodeImage(context, page, maxLongSide);
            bitmap = decoded.bitmap;
            orientation = decoded.orientation;
        }
        Bitmap oriented = applyExif(bitmap, orientation);
        if (oriented != bitmap) bitmap.recycle();
        // Product rule agreed with the teacher: a batch is photographed vertically.
        if (oriented.getWidth() > oriented.getHeight() * 1.04f) {
            Bitmap rotated = rotate(oriented, 90f);
            oriented.recycle();
            oriented = rotated;
        }
        return oriented;
    }

    private static void validateImage(Context context, Uri uri, String name) throws IOException {
        BitmapFactory.Options options = new BitmapFactory.Options();
        options.inJustDecodeBounds = true;
        try (InputStream input = context.getContentResolver().openInputStream(uri)) {
            BitmapFactory.decodeStream(input, null, options);
        }
        if (options.outWidth <= 0 || options.outHeight <= 0) {
            throw new IOException("不支持或已损坏的图片：" + name);
        }
    }

    private static ImageOpenResult decodeImage(Context context, Project.PageItem page, int maxLongSide) throws IOException {
        BitmapFactory.Options bounds = new BitmapFactory.Options();
        bounds.inJustDecodeBounds = true;
        try (InputStream input = openInput(context, page)) {
            BitmapFactory.decodeStream(input, null, bounds);
        }
        if (bounds.outWidth <= 0 || bounds.outHeight <= 0) throw new IOException("图片无法解码：" + page.displayName);
        int sample = 1;
        while (Math.max(bounds.outWidth / sample, bounds.outHeight / sample) > maxLongSide * 1.35f) sample *= 2;
        BitmapFactory.Options options = new BitmapFactory.Options();
        options.inSampleSize = Math.max(1, sample);
        options.inPreferredConfig = Bitmap.Config.ARGB_8888;
        Bitmap bitmap;
        try (InputStream input = openInput(context, page)) {
            bitmap = BitmapFactory.decodeStream(input, null, options);
        }
        if (bitmap == null) throw new IOException("图片解码失败：" + page.displayName);

        int orientation = readOrientation(context, page);
        int longSide = Math.max(bitmap.getWidth(), bitmap.getHeight());
        if (longSide > maxLongSide) {
            float scale = maxLongSide / (float) longSide;
            Bitmap smaller = Bitmap.createScaledBitmap(bitmap,
                    Math.max(1, Math.round(bitmap.getWidth() * scale)),
                    Math.max(1, Math.round(bitmap.getHeight() * scale)), true);
            bitmap.recycle();
            bitmap = smaller;
        }
        return new ImageOpenResult(bitmap, orientation);
    }

    private static int readOrientation(Context context, Project.PageItem page) {
        try {
            ExifInterface exif;
            if (page.localPath != null && !page.localPath.isEmpty()) {
                exif = new ExifInterface(page.localPath);
            } else {
                try (ParcelFileDescriptor descriptor = context.getContentResolver().openFileDescriptor(Uri.parse(page.sourceUri), "r")) {
                    if (descriptor == null) return ExifInterface.ORIENTATION_NORMAL;
                    exif = new ExifInterface(descriptor.getFileDescriptor());
                    return exif.getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL);
                }
            }
            return exif.getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL);
        } catch (Exception ignored) {
            return ExifInterface.ORIENTATION_NORMAL;
        }
    }

    private static Bitmap renderPdfPage(Context context, Project.PageItem item, int maxLongSide) throws IOException {
        Uri uri = Uri.parse(item.sourceUri);
        try (ParcelFileDescriptor descriptor = context.getContentResolver().openFileDescriptor(uri, "r")) {
            if (descriptor == null) throw new FileNotFoundException("PDF 已移动或无读取权限");
            try (PdfRenderer renderer = new PdfRenderer(descriptor)) {
                if (item.pdfPageIndex < 0 || item.pdfPageIndex >= renderer.getPageCount()) {
                    throw new IOException("PDF 页码无效");
                }
                try (PdfRenderer.Page page = renderer.openPage(item.pdfPageIndex)) {
                    float scale = maxLongSide / (float) Math.max(page.getWidth(), page.getHeight());
                    scale = Math.min(2.4f, Math.max(0.5f, scale));
                    int width = Math.max(1, Math.round(page.getWidth() * scale));
                    int height = Math.max(1, Math.round(page.getHeight() * scale));
                    Bitmap bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888);
                    bitmap.eraseColor(Color.WHITE);
                    Matrix matrix = new Matrix();
                    matrix.setScale(scale, scale);
                    page.render(bitmap, null, matrix, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY);
                    return bitmap;
                }
            }
        }
    }

    private static InputStream openInput(Context context, Project.PageItem page) throws IOException {
        if (page.localPath != null && !page.localPath.isEmpty()) {
            return new FileInputStream(page.localPath);
        }
        InputStream input = context.getContentResolver().openInputStream(Uri.parse(page.sourceUri));
        if (input == null) throw new FileNotFoundException("原图已移动或无读取权限：" + page.displayName);
        return input;
    }

    private static Bitmap applyExif(Bitmap source, int orientation) {
        Matrix matrix = new Matrix();
        switch (orientation) {
            case ExifInterface.ORIENTATION_FLIP_HORIZONTAL:
                matrix.setScale(-1f, 1f);
                break;
            case ExifInterface.ORIENTATION_ROTATE_180:
                matrix.setRotate(180f);
                break;
            case ExifInterface.ORIENTATION_FLIP_VERTICAL:
                matrix.setScale(1f, -1f);
                break;
            case ExifInterface.ORIENTATION_TRANSPOSE:
                matrix.setRotate(90f);
                matrix.postScale(-1f, 1f);
                break;
            case ExifInterface.ORIENTATION_ROTATE_90:
                matrix.setRotate(90f);
                break;
            case ExifInterface.ORIENTATION_TRANSVERSE:
                matrix.setRotate(-90f);
                matrix.postScale(-1f, 1f);
                break;
            case ExifInterface.ORIENTATION_ROTATE_270:
                matrix.setRotate(-90f);
                break;
            default:
                return source;
        }
        return Bitmap.createBitmap(source, 0, 0, source.getWidth(), source.getHeight(), matrix, true);
    }

    private static Bitmap rotate(Bitmap source, float degrees) {
        Matrix matrix = new Matrix();
        matrix.setRotate(degrees);
        return Bitmap.createBitmap(source, 0, 0, source.getWidth(), source.getHeight(), matrix, true);
    }

    private static String displayName(ContentResolver resolver, Uri uri) {
        if ("content".equalsIgnoreCase(uri.getScheme())) {
            try (Cursor cursor = resolver.query(uri, new String[]{OpenableColumns.DISPLAY_NAME}, null, null, null)) {
                if (cursor != null && cursor.moveToFirst()) {
                    int index = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME);
                    if (index >= 0) {
                        String value = cursor.getString(index);
                        if (value != null && !value.trim().isEmpty()) return value;
                    }
                }
            } catch (Exception ignored) { }
        }
        String tail = uri.getLastPathSegment();
        return tail == null || tail.trim().isEmpty() ? "练习图片" : new File(tail).getName();
    }

    private static String stripExtension(String name) {
        if (name == null || name.trim().isEmpty()) return "学生";
        int dot = name.lastIndexOf('.');
        String value = dot > 0 ? name.substring(0, dot) : name;
        return value.trim().isEmpty() ? "学生" : value.trim();
    }

    private static final class ImageOpenResult {
        final Bitmap bitmap;
        final int orientation;

        ImageOpenResult(Bitmap bitmap, int orientation) {
            this.bitmap = bitmap;
            this.orientation = orientation;
        }
    }
}
