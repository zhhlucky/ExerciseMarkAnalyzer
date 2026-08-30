package com.exercisemark.mobile.storage;

import android.content.Context;

import com.exercisemark.mobile.model.Project;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

/** Owns all disposable application data. */
public final class ProjectStore {
    private final Context context;
    private final File currentDir;
    private final File sourceDir;
    private final File previewDir;

    public ProjectStore(Context context) {
        this.context = context.getApplicationContext();
        this.currentDir = new File(this.context.getFilesDir(), "current");
        this.sourceDir = new File(currentDir, "camera");
        this.previewDir = new File(this.context.getCacheDir(), "page-previews");
        ensureDirectories();
    }

    public synchronized Project load() {
        File file = projectFile();
        if (!file.isFile()) return new Project();
        try {
            byte[] bytes = readAll(file);
            String json = new String(bytes, StandardCharsets.UTF_8);
            return Project.fromJson(new JSONObject(json));
        } catch (Exception error) {
            File preserved = new File(currentDir, "project-corrupt-" + timestamp() + ".json");
            // Preserve the broken file for diagnosis; the user can remove it with 清空全部.
            //noinspection ResultOfMethodCallIgnored
            file.renameTo(preserved);
            return new Project();
        }
    }

    public synchronized void save(Project project) throws IOException {
        ensureDirectories();
        project.updatedAt = System.currentTimeMillis();
        File target = projectFile();
        File temporary = new File(currentDir, "project.json.tmp");
        byte[] bytes;
        try {
            bytes = project.toJson().toString().getBytes(StandardCharsets.UTF_8);
        } catch (Exception error) {
            throw new IOException("成绩数据序列化失败", error);
        }
        try (FileOutputStream stream = new FileOutputStream(temporary, false)) {
            stream.write(bytes);
            stream.flush();
            stream.getFD().sync();
        }
        if (target.exists() && !target.delete()) {
            throw new IOException("无法替换旧成绩数据");
        }
        if (!temporary.renameTo(target)) {
            throw new IOException("无法保存成绩数据");
        }
    }

    public synchronized File createCameraFile() throws IOException {
        ensureDirectories();
        File file = new File(sourceDir, "camera-" + timestamp() + ".jpg");
        if (!file.createNewFile()) {
            throw new IOException("无法建立拍照文件");
        }
        return file;
    }

    public File resolveCameraFile(String name) throws IOException {
        String safeName = name == null ? "" : new File(name).getName();
        File candidate = new File(sourceDir, safeName).getCanonicalFile();
        File canonicalRoot = sourceDir.getCanonicalFile();
        if (!candidate.getPath().startsWith(canonicalRoot.getPath() + File.separator)) {
            throw new IOException("无效拍照文件路径");
        }
        return candidate;
    }

    public File previewFile(String pageId) {
        ensureDirectories();
        String safe = pageId == null ? "unknown" : pageId.replaceAll("[^A-Za-z0-9_-]", "_");
        return new File(previewDir, safe + ".jpg");
    }

    public synchronized void clearPreviewCache() {
        deleteTree(previewDir);
        //noinspection ResultOfMethodCallIgnored
        previewDir.mkdirs();
    }

    /**
     * Implements the requested one-click reset: result JSON, camera originals and every
     * internal preview/cache file are deleted. Gallery originals are never owned by the app.
     */
    public synchronized void clearAll() {
        deleteTree(currentDir);
        deleteTree(previewDir);
        deleteTree(new File(context.getCacheDir(), "imports"));
        ensureDirectories();
    }

    public long usedBytes() {
        return sizeOf(currentDir) + sizeOf(previewDir) + sizeOf(new File(context.getCacheDir(), "imports"));
    }

    private File projectFile() {
        return new File(currentDir, "project.json");
    }

    private void ensureDirectories() {
        //noinspection ResultOfMethodCallIgnored
        currentDir.mkdirs();
        //noinspection ResultOfMethodCallIgnored
        sourceDir.mkdirs();
        //noinspection ResultOfMethodCallIgnored
        previewDir.mkdirs();
    }

    private static byte[] readAll(File file) throws IOException {
        try (FileInputStream input = new FileInputStream(file);
             ByteArrayOutputStream output = new ByteArrayOutputStream((int) Math.min(file.length(), 1024 * 1024))) {
            byte[] buffer = new byte[8192];
            int read;
            while ((read = input.read(buffer)) >= 0) {
                if (read > 0) output.write(buffer, 0, read);
            }
            return output.toByteArray();
        }
    }

    private static long sizeOf(File file) {
        if (file == null || !file.exists()) return 0;
        if (file.isFile()) return file.length();
        long total = 0;
        File[] children = file.listFiles();
        if (children != null) {
            for (File child : children) total += sizeOf(child);
        }
        return total;
    }

    private static void deleteTree(File file) {
        if (file == null || !file.exists()) return;
        if (file.isDirectory()) {
            File[] children = file.listFiles();
            if (children != null) {
                for (File child : children) deleteTree(child);
            }
        }
        //noinspection ResultOfMethodCallIgnored
        file.delete();
    }

    private static String timestamp() {
        return new SimpleDateFormat("yyyyMMdd-HHmmss-SSS", Locale.US).format(new Date());
    }
}
