package com.exercisemark.mobile;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ClipData;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.provider.MediaStore;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.AdapterView;
import android.widget.ArrayAdapter;
import android.widget.BaseAdapter;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.GridView;
import android.widget.HorizontalScrollView;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.ProgressBar;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.Toast;
import android.util.LruCache;

import com.exercisemark.mobile.export.XlsxExporter;
import com.exercisemark.mobile.io.DocumentImporter;
import com.exercisemark.mobile.model.Project;
import com.exercisemark.mobile.storage.ProjectStore;
import com.exercisemark.mobile.ui.QuestionEditorView;
import com.exercisemark.mobile.vision.ImagePipeline;
import com.exercisemark.mobile.vision.MarkClassifier;
import com.exercisemark.mobile.vision.QuestionDetector;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Date;
import java.util.HashSet;
import java.util.Iterator;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** Single-screen, local-only teacher workflow. */
public final class MainActivity extends Activity {
    private static final int REQUEST_IMPORT = 101;
    private static final int REQUEST_CAMERA = 102;
    private static final int REQUEST_EXPORT = 103;
    private static final int SCREEN_IMPORT = 0;
    private static final int SCREEN_REGIONS = 1;
    private static final int SCREEN_STATS = 2;
    private static final int SCREEN_REVIEW = 3;

    private final Handler mainHandler = new Handler(Looper.getMainLooper());
    private final ExecutorService workExecutor = Executors.newSingleThreadExecutor();
    private final ExecutorService thumbnailExecutor = Executors.newFixedThreadPool(2);
    private final LruCache<String, Bitmap> thumbnailCache = new LruCache<String, Bitmap>(12 * 1024 * 1024) {
        @Override protected int sizeOf(String key, Bitmap value) { return value.getByteCount(); }
    };

    private ProjectStore store;
    private Project project;
    private ImagePipeline.Reference reference;
    private File pendingCameraFile;
    private FrameLayout container;
    private TextView statusText;
    private TextView cacheSize;
    private ProgressBar progress;
    private Button cameraButton;
    private Button importButton;
    private Button analyzeButton;
    private Button exportButton;
    private Button clearButton;
    private Button navImport;
    private Button navRegions;
    private Button navStats;
    private Button navReview;
    private QuestionEditorView editorView;
    private TextView editorStatus;
    private int currentScreen = SCREEN_IMPORT;
    private int selectedReviewQuestion;
    private volatile boolean analyzing;
    private volatile boolean cancelRequested;
    private volatile int generation;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_main);
        store = new ProjectStore(this);
        project = store.load();
        bindViews();
        wireActions();
        if (savedInstanceState != null) {
            currentScreen = savedInstanceState.getInt("screen", SCREEN_IMPORT);
            String pending = savedInstanceState.getString("pendingCamera", "");
            if (!pending.isEmpty()) pendingCameraFile = new File(pending);
        } else if (project.analyzed) {
            currentScreen = SCREEN_STATS;
        } else if (!project.questions.isEmpty()) {
            currentScreen = SCREEN_REGIONS;
        }
        showScreen(currentScreen);
        updateHeader();
    }

    @Override
    protected void onSaveInstanceState(Bundle outState) {
        super.onSaveInstanceState(outState);
        outState.putInt("screen", currentScreen);
        outState.putString("pendingCamera", pendingCameraFile == null ? "" : pendingCameraFile.getAbsolutePath());
    }

    @Override
    protected void onDestroy() {
        generation++;
        cancelRequested = true;
        workExecutor.shutdownNow();
        thumbnailExecutor.shutdownNow();
        if (reference != null) reference.close();
        reference = null;
        super.onDestroy();
    }

    private void bindViews() {
        container = findViewById(R.id.screen_container);
        statusText = findViewById(R.id.status_text);
        cacheSize = findViewById(R.id.cache_size);
        progress = findViewById(R.id.progress);
        cameraButton = findViewById(R.id.action_camera);
        importButton = findViewById(R.id.action_import);
        analyzeButton = findViewById(R.id.action_analyze);
        exportButton = findViewById(R.id.action_export);
        clearButton = findViewById(R.id.action_clear);
        navImport = findViewById(R.id.nav_import);
        navRegions = findViewById(R.id.nav_regions);
        navStats = findViewById(R.id.nav_stats);
        navReview = findViewById(R.id.nav_review);
    }

    private void wireActions() {
        cameraButton.setOnClickListener(v -> launchCamera());
        importButton.setOnClickListener(v -> launchImport());
        analyzeButton.setOnClickListener(v -> startAnalysis());
        exportButton.setOnClickListener(v -> launchExport());
        clearButton.setOnClickListener(v -> clearEverything());
        navImport.setOnClickListener(v -> showScreen(SCREEN_IMPORT));
        navRegions.setOnClickListener(v -> showScreen(SCREEN_REGIONS));
        navStats.setOnClickListener(v -> showScreen(SCREEN_STATS));
        navReview.setOnClickListener(v -> showScreen(SCREEN_REVIEW));
    }

    private void launchCamera() {
        if (analyzing || project.pages.size() >= Project.MAX_PAGES) {
            toast(project.pages.size() >= Project.MAX_PAGES ? "已经达到 150 张上限" : "正在识别，请稍候");
            return;
        }
        try {
            pendingCameraFile = store.createCameraFile();
            Uri output = CaptureFileProvider.uriFor(pendingCameraFile);
            Intent intent = new Intent(MediaStore.ACTION_IMAGE_CAPTURE);
            intent.putExtra(MediaStore.EXTRA_OUTPUT, output);
            intent.setClipData(ClipData.newRawUri("练习照片", output));
            intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
            if (intent.resolveActivity(getPackageManager()) == null) {
                toast("手机上没有可用的相机应用");
                return;
            }
            startActivityForResult(intent, REQUEST_CAMERA);
        } catch (Exception error) {
            toast("无法启动相机：" + safeMessage(error));
        }
    }

    private void launchImport() {
        if (analyzing) {
            toast("正在识别，请稍候");
            return;
        }
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.setType("*/*");
        intent.putExtra(Intent.EXTRA_MIME_TYPES, new String[]{"image/jpeg", "image/png", "application/pdf"});
        intent.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
        intent.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION | Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION);
        startActivityForResult(intent, REQUEST_IMPORT);
    }

    private void launchExport() {
        if (!project.analyzed || project.decisions.isEmpty()) {
            toast("请先完成识别再导出");
            return;
        }
        Intent intent = new Intent(Intent.ACTION_CREATE_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.setType(XlsxExporter.MIME);
        intent.putExtra(Intent.EXTRA_TITLE, "班级统计-" + new SimpleDateFormat("yyyyMMdd-HHmm", Locale.CHINA).format(new Date()) + ".xlsx");
        startActivityForResult(intent, REQUEST_EXPORT);
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode == REQUEST_CAMERA) {
            if (resultCode == RESULT_OK && pendingCameraFile != null) addCameraPage(pendingCameraFile);
            else if (pendingCameraFile != null && pendingCameraFile.length() == 0) {
                //noinspection ResultOfMethodCallIgnored
                pendingCameraFile.delete();
            }
            pendingCameraFile = null;
            return;
        }
        if (requestCode == REQUEST_IMPORT && resultCode == RESULT_OK && data != null) {
            ArrayList<Uri> uris = collectUris(data);
            if (!uris.isEmpty()) importUris(uris, data.getFlags());
            return;
        }
        if (requestCode == REQUEST_EXPORT && resultCode == RESULT_OK && data != null && data.getData() != null) {
            exportTo(data.getData());
        }
    }

    private ArrayList<Uri> collectUris(Intent data) {
        ArrayList<Uri> result = new ArrayList<>();
        Set<String> seen = new HashSet<>();
        if (data.getData() != null && seen.add(data.getData().toString())) result.add(data.getData());
        ClipData clip = data.getClipData();
        if (clip != null) {
            for (int i = 0; i < clip.getItemCount(); i++) {
                Uri uri = clip.getItemAt(i).getUri();
                if (uri != null && seen.add(uri.toString())) result.add(uri);
            }
        }
        return result;
    }

    private void importUris(ArrayList<Uri> uris, int flags) {
        setBusy(true, "正在读取所选文件…", 0);
        int taskGeneration = generation;
        Project batch = project;
        workExecutor.execute(() -> {
            try {
                DocumentImporter.ImportResult imported = DocumentImporter.inspectUris(
                        this, uris, batch.pages.size(), flags,
                        (completed, total, message) -> postProgress(taskGeneration, message, total == 0 ? 0 : completed * 100 / total));
                final boolean wasEmpty;
                synchronized (store) {
                    if (taskGeneration != generation) return;
                    wasEmpty = batch.pages.isEmpty();
                    batch.pages.addAll(imported.pages);
                    renumberPages(batch);
                    batch.analyzed = false;
                    store.save(batch);
                }
                mainHandler.post(() -> {
                    if (taskGeneration != generation) return;
                    setBusy(false, "已导入 " + project.pages.size() + " / 150 张", 100);
                    updateHeader();
                    showScreen(SCREEN_IMPORT);
                    if (!imported.warnings.isEmpty()) toast(imported.warnings.get(0));
                    if (wasEmpty && !project.pages.isEmpty()) prepareReference(true);
                });
            } catch (Exception error) {
                postError(taskGeneration, "导入失败：" + safeMessage(error));
            }
        });
    }

    private void addCameraPage(File file) {
        setBusy(true, "正在读取照片…", 10);
        int taskGeneration = generation;
        Project batch = project;
        workExecutor.execute(() -> {
            try {
                Project.PageItem page = DocumentImporter.fromCamera(file, batch.pages.size());
                final boolean wasEmpty;
                synchronized (store) {
                    if (taskGeneration != generation) return;
                    wasEmpty = batch.pages.isEmpty();
                    batch.pages.add(page);
                    batch.analyzed = false;
                    store.save(batch);
                }
                mainHandler.post(() -> {
                    if (taskGeneration != generation) return;
                    setBusy(false, "照片已加入：" + project.pages.size() + " / 150", 100);
                    updateHeader();
                    showScreen(SCREEN_IMPORT);
                    if (wasEmpty) prepareReference(true);
                });
            } catch (Exception error) {
                postError(taskGeneration, "照片读取失败：" + safeMessage(error));
            }
        });
    }

    private void prepareReference(boolean redetect) {
        if (project.pages.isEmpty() || analyzing) return;
        setBusy(true, "正在转正首张练习并定位题号…", 15);
        int taskGeneration = generation;
        Project batch = project;
        Project.PageItem first = project.pages.get(0);
        workExecutor.execute(() -> {
            Bitmap raw = null;
            ImagePipeline.Reference prepared = null;
            try {
                raw = DocumentImporter.loadPage(this, first, 2300);
                prepared = ImagePipeline.createReference(raw);
                QuestionDetector.Detection detection = redetect || project.questions.isEmpty()
                        ? QuestionDetector.detect(prepared.bitmap) : null;
                synchronized (store) {
                    if (taskGeneration != generation) {
                        prepared.close();
                        return;
                    }
                    batch.referenceWidth = prepared.bitmap.getWidth();
                    batch.referenceHeight = prepared.bitmap.getHeight();
                    if (detection != null) batch.replaceQuestions(detection.regions);
                    ImagePipeline.saveReviewPreview(prepared.bitmap, store.previewFile(first.id));
                    store.save(batch);
                }
                ImagePipeline.Reference finalPrepared = prepared;
                mainHandler.post(() -> {
                    if (taskGeneration != generation) {
                        finalPrepared.close();
                        return;
                    }
                    if (reference != null) reference.close();
                    reference = finalPrepared;
                    setBusy(false,
                            detection == null ? "首张练习已转正" : detection.message,
                            100);
                    showScreen(SCREEN_REGIONS);
                    updateHeader();
                });
            } catch (Exception error) {
                if (prepared != null) prepared.close();
                postError(taskGeneration, "首张练习处理失败：" + safeMessage(error));
            } finally {
                if (raw != null) raw.recycle();
            }
        });
    }

    private void startAnalysis() {
        if (analyzing) return;
        if (project.pages.isEmpty()) {
            toast("请先拍照或导入练习");
            return;
        }
        if (editorView != null && currentScreen == SCREEN_REGIONS) {
            ArrayList<Project.QuestionRegion> edited = editorView.getRegions();
            if (!edited.isEmpty()) project.replaceQuestions(edited);
        }
        if (project.questions.isEmpty()) {
            toast("请先确认题区");
            prepareReference(true);
            return;
        }
        cancelRequested = false;
        analyzing = true;
        setBusy(true, "准备识别 0 / " + project.pages.size(), 0);
        store.clearPreviewCache();
        thumbnailCache.evictAll();
        final int taskGeneration = generation;
        final Project batch = project;
        final ArrayList<Project.PageItem> pages = new ArrayList<>(batch.pages);
        final ArrayList<Project.QuestionRegion> questions = new ArrayList<>();
        for (Project.QuestionRegion region : batch.questions) questions.add(region.copy());

        workExecutor.execute(() -> {
            long started = System.currentTimeMillis();
            Bitmap rawReference = null;
            ImagePipeline.Reference workReference = null;
            try {
                batch.clearDecisions();
                rawReference = DocumentImporter.loadPage(this, pages.get(0), 2300);
                workReference = ImagePipeline.createReference(rawReference);
                batch.referenceWidth = workReference.bitmap.getWidth();
                batch.referenceHeight = workReference.bitmap.getHeight();
                ImagePipeline.BatchBaseline baseline = new ImagePipeline.BatchBaseline(
                        workReference.bitmap.getWidth(), workReference.bitmap.getHeight());
                int samples = Math.min(12, pages.size());
                for (int i = 0; i < samples; i++) {
                    checkCancelled(taskGeneration);
                    int pageIndex = samples == 1 ? 0 : Math.round(i * (pages.size() - 1f) / (samples - 1f));
                    Project.PageItem item = pages.get(pageIndex);
                    postProgress(taskGeneration, "建立纸面基准 " + (i + 1) + " / " + samples, (i + 1) * 15 / samples);
                    if (pageIndex == 0) {
                        baseline.add(workReference.bitmap);
                    } else {
                        Bitmap raw = null;
                        try {
                            raw = DocumentImporter.loadPage(this, item, 2200);
                            try (ImagePipeline.Alignment aligned = ImagePipeline.align(raw, workReference)) {
                                baseline.add(aligned.bitmap);
                            }
                        } catch (Exception sampleError) {
                            item.warning = "纸面基准采样失败：" + safeMessage(sampleError);
                        } finally {
                            if (raw != null) raw.recycle();
                        }
                    }
                }

                for (int pageIndex = 0; pageIndex < pages.size(); pageIndex++) {
                    checkCancelled(taskGeneration);
                    Project.PageItem item = pages.get(pageIndex);
                    int percent = 15 + Math.round(pageIndex * 84f / Math.max(1, pages.size()));
                    postProgress(taskGeneration,
                            "正在识别… 第 " + (pageIndex + 1) + " / " + pages.size() + " 张",
                            percent);
                    Bitmap raw = null;
                    Bitmap alignedBitmap = null;
                    ImagePipeline.Alignment alignment = null;
                    try {
                        if (pageIndex == 0) {
                            alignedBitmap = workReference.bitmap;
                            item.warning = workReference.cornerConfidence < 0.42f ? "首张纸张边缘不够清楚，请复核" : "";
                        } else {
                            raw = DocumentImporter.loadPage(this, item, 2200);
                            alignment = ImagePipeline.align(raw, workReference);
                            alignedBitmap = alignment.bitmap;
                            item.warning = alignment.warning();
                        }
                        int[] pixels = MarkClassifier.readPixels(alignedBitmap);
                        for (Project.QuestionRegion question : questions) {
                            Project.Decision decision = MarkClassifier.classify(
                                    pixels, alignedBitmap.getWidth(), alignedBitmap.getHeight(),
                                    question, baseline, item.id);
                            batch.putDecision(decision);
                        }
                        synchronized (store) {
                            checkCancelled(taskGeneration);
                            ImagePipeline.saveReviewPreview(alignedBitmap, store.previewFile(item.id));
                        }
                    } catch (Exception pageError) {
                        item.warning = "整页识别失败：" + safeMessage(pageError);
                    } finally {
                        if (alignment != null) alignment.close();
                        if (raw != null) raw.recycle();
                    }
                    if ((pageIndex + 1) % 10 == 0) {
                        synchronized (store) {
                            checkCancelled(taskGeneration);
                            store.save(batch);
                        }
                    }
                }
                checkCancelled(taskGeneration);
                batch.analyzed = true;
                synchronized (store) {
                    checkCancelled(taskGeneration);
                    store.save(batch);
                }
                long elapsed = System.currentTimeMillis() - started;
                ImagePipeline.Reference finalReference = workReference;
                workReference = null;
                mainHandler.post(() -> {
                    if (taskGeneration != generation) {
                        finalReference.close();
                        return;
                    }
                    if (reference != null) reference.close();
                    reference = finalReference;
                    analyzing = false;
                    setBusy(false,
                            "完成 " + batch.pages.size() + " / " + batch.pages.size()
                                    + " 张，用时 " + formatDuration(elapsed) + "；可点击复核改判",
                            100);
                    updateHeader();
                    showScreen(SCREEN_STATS);
                });
            } catch (CancelledException ignored) {
                if (taskGeneration == generation) {
                    mainHandler.post(() -> {
                        analyzing = false;
                        setBusy(false, "识别已停止", 0);
                    });
                }
            } catch (Exception error) {
                postError(taskGeneration, "识别失败：" + safeMessage(error));
            } finally {
                if (rawReference != null) rawReference.recycle();
                if (workReference != null) workReference.close();
            }
        });
    }

    private void exportTo(Uri uri) {
        setBusy(true, "正在生成 Excel…", 20);
        int taskGeneration = generation;
        Project batch = project;
        workExecutor.execute(() -> {
            try (OutputStream output = getContentResolver().openOutputStream(uri, "w")) {
                if (output == null) throw new IOException("无法写入所选位置");
                XlsxExporter.write(batch, output);
                mainHandler.post(() -> {
                    setBusy(false, "Excel 已导出", 100);
                    toast("班级统计.xlsx 已保存");
                });
            } catch (Exception error) {
                postError(taskGeneration, "导出失败：" + safeMessage(error));
            }
        });
    }

    private void clearEverything() {
        cancelRequested = true;
        generation++;
        analyzing = false;
        Project previous = project;
        project = new Project();
        if (reference != null) reference.close();
        reference = null;
        thumbnailCache.evictAll();
        releaseUriPermissions(previous);
        store.clearAll();
        pendingCameraFile = null;
        selectedReviewQuestion = 0;
        setBusy(false, "已清空成绩、拍照原图、复核预览和后台缓存", 0);
        updateHeader();
        showScreen(SCREEN_IMPORT);
        toast("已恢复到初始状态");
    }

    private void releaseUriPermissions(Project previous) {
        Set<String> released = new HashSet<>();
        for (Project.PageItem page : previous.pages) {
            if (page.sourceUri == null || page.sourceUri.isEmpty() || !released.add(page.sourceUri)) continue;
            try {
                getContentResolver().releasePersistableUriPermission(
                        Uri.parse(page.sourceUri), Intent.FLAG_GRANT_READ_URI_PERMISSION);
            } catch (Exception ignored) {
                // Temporary gallery grants do not need explicit release.
            }
        }
    }

    private void showScreen(int screen) {
        currentScreen = screen;
        container.removeAllViews();
        if (screen == SCREEN_IMPORT) showImportScreen();
        else if (screen == SCREEN_REGIONS) showRegionScreen();
        else if (screen == SCREEN_STATS) showStatsScreen();
        else showReviewScreen(selectedReviewQuestion);
        updateNavigation();
    }

    private void showImportScreen() {
        if (project.pages.isEmpty()) {
            LinearLayout empty = vertical(Gravity.CENTER);
            TextView icon = text("＋", 48, R.color.brand, Typeface.BOLD);
            TextView title = text(getString(R.string.empty_title), 20, R.color.text_primary, Typeface.BOLD);
            TextView body = text(getString(R.string.empty_body), 14, R.color.text_secondary, Typeface.NORMAL);
            body.setGravity(Gravity.CENTER);
            body.setPadding(dp(28), dp(10), dp(28), dp(20));
            Button camera = primaryButton("拍照导入");
            camera.setOnClickListener(v -> launchCamera());
            Button gallery = secondaryButton("从相册 / PDF 导入");
            gallery.setOnClickListener(v -> launchImport());
            LinearLayout.LayoutParams buttonParams = new LinearLayout.LayoutParams(dp(220), dp(48));
            buttonParams.topMargin = dp(10);
            empty.addView(icon);
            empty.addView(title);
            empty.addView(body);
            empty.addView(camera, buttonParams);
            empty.addView(gallery, buttonParams);
            container.addView(empty, match());
            return;
        }
        LinearLayout root = vertical(Gravity.TOP);
        TextView summary = text("已导入 " + project.pages.size() + " / 150 张", 20, R.color.text_primary, Typeface.BOLD);
        TextView hint = text("首张用于建立当前批次题区；相册原图不会复制。长按某一行可移除。", 13, R.color.text_secondary, Typeface.NORMAL);
        hint.setPadding(0, dp(4), 0, dp(10));
        root.addView(summary);
        root.addView(hint);
        ListView list = new ListView(this);
        list.setDividerHeight(1);
        list.setAdapter(new PageAdapter());
        list.setOnItemLongClickListener((parent, view, position, id) -> {
            if (analyzing) return true;
            removePage(position);
            return true;
        });
        root.addView(list, weighted());
        container.addView(root, match());
    }

    private void removePage(int position) {
        if (position < 0 || position >= project.pages.size()) return;
        Project.PageItem removed = project.pages.remove(position);
        Iterator<String> keys = project.decisions.keySet().iterator();
        while (keys.hasNext()) {
            if (keys.next().startsWith(removed.id + "|")) keys.remove();
        }
        if (removed.localPath != null && !removed.localPath.isEmpty()) {
            // This is an app-owned camera file, never a gallery original.
            //noinspection ResultOfMethodCallIgnored
            new File(removed.localPath).delete();
        }
        //noinspection ResultOfMethodCallIgnored
        store.previewFile(removed.id).delete();
        renumberPages();
        project.analyzed = false;
        if (position == 0) {
            project.questions.clear();
            project.clearDecisions();
            if (reference != null) reference.close();
            reference = null;
        }
        saveQuietly();
        updateHeader();
        showScreen(SCREEN_IMPORT);
        if (position == 0 && !project.pages.isEmpty()) prepareReference(true);
    }

    private void showRegionScreen() {
        if (project.pages.isEmpty()) {
            showMessage("还没有练习图片", "先到“导入”拍照或选择相册图片。", "去导入", () -> showScreen(SCREEN_IMPORT));
            return;
        }
        if (reference == null) {
            showMessage("正在准备首张练习", "程序会自动转正纸张并提出题区。", "开始准备", () -> prepareReference(project.questions.isEmpty()));
            return;
        }
        LinearLayout root = vertical(Gravity.TOP);
        editorStatus = text("蓝框 " + project.questions.size() + " 个。拖框移动；拖四边调大小；双击空白处新增。", 13, R.color.text_secondary, Typeface.NORMAL);
        editorStatus.setPadding(0, 0, 0, dp(6));
        root.addView(editorStatus);
        editorView = new QuestionEditorView(this);
        editorView.setPageBitmap(reference.bitmap);
        editorView.setRegions(project.questions);
        editorView.setOnRegionsChangedListener((count, selected) -> {
            if (editorStatus != null) editorStatus.setText("蓝框 " + count + " 个；当前 " + (selected < 0 ? "未选择" : "第 " + (selected + 1) + " 个"));
        });
        root.addView(editorView, weighted());

        HorizontalScrollView scroll = new HorizontalScrollView(this);
        scroll.setHorizontalScrollBarEnabled(false);
        LinearLayout actions = new LinearLayout(this);
        actions.setOrientation(LinearLayout.HORIZONTAL);
        actions.setPadding(0, dp(8), 0, 0);
        Button auto = secondaryButton("自动重识别");
        Button add = secondaryButton("＋题区");
        Button split = secondaryButton("一分为二");
        Button remove = secondaryButton("删除");
        Button rename = secondaryButton("改题号");
        Button whole = secondaryButton("整页一题");
        Button save = primaryButton("保存题区");
        auto.setOnClickListener(v -> redetectRegionsInEditor());
        add.setOnClickListener(v -> editorView.addRegion());
        split.setOnClickListener(v -> editorView.splitSelected());
        remove.setOnClickListener(v -> editorView.deleteSelected());
        rename.setOnClickListener(v -> renameSelectedRegion());
        whole.setOnClickListener(v -> editorView.makeWholePage());
        save.setOnClickListener(v -> saveEditorRegions());
        for (Button button : new Button[]{auto, add, split, remove, rename, whole, save}) {
            LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, dp(46));
            params.rightMargin = dp(8);
            actions.addView(button, params);
        }
        scroll.addView(actions);
        root.addView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        container.addView(root, match());
    }

    private void redetectRegionsInEditor() {
        if (reference == null || editorView == null) return;
        QuestionDetector.Detection detection = QuestionDetector.detect(reference.bitmap);
        editorView.setRegions(detection.regions);
        setBusy(false, detection.message, 100);
    }

    private void renameSelectedRegion() {
        if (editorView == null || editorView.getSelectedRegion() == null) {
            toast("请先点选一个题框");
            return;
        }
        EditText input = new EditText(this);
        input.setSingleLine(true);
        input.setText(editorView.getSelectedRegion().label);
        input.selectAll();
        new AlertDialog.Builder(this)
                .setTitle("题号名称")
                .setView(input)
                .setPositiveButton("保存", (dialog, which) -> editorView.setSelectedLabel(input.getText().toString()))
                .setNegativeButton("取消", null)
                .show();
    }

    private void saveEditorRegions() {
        if (editorView == null || editorView.getRegions().isEmpty()) {
            toast("至少保留一个题区");
            return;
        }
        project.replaceQuestions(editorView.getRegions());
        saveQuietly();
        setBusy(false, "已保存 " + project.questions.size() + " 个题区；填空题多个空和画图题均按整题范围聚合", 100);
        updateHeader();
        toast("题区已保存");
    }

    private void showStatsScreen() {
        if (!project.analyzed) {
            showMessage("还没有统计结果", project.pages.isEmpty() ? "请先导入练习。" : "题区确认后点击“开始识别”。", "开始识别", this::startAnalysis);
            return;
        }
        LinearLayout root = vertical(Gravity.TOP);
        LinearLayout tabs = new LinearLayout(this);
        tabs.setOrientation(LinearLayout.HORIZONTAL);
        Button questions = secondaryButton("每题统计");
        Button students = secondaryButton("学生统计");
        Button top = secondaryButton("错误 TOP10");
        Button anomalies = secondaryButton("异常");
        for (Button button : new Button[]{questions, students, top, anomalies}) {
            LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(0, dp(44), 1f);
            params.rightMargin = dp(5);
            tabs.addView(button, params);
        }
        root.addView(tabs);
        TextView summary = text(overallSummary(), 14, R.color.text_secondary, Typeface.NORMAL);
        summary.setPadding(0, dp(8), 0, dp(6));
        root.addView(summary);
        ListView list = new ListView(this);
        root.addView(list, weighted());
        questions.setOnClickListener(v -> showQuestionStats(list));
        students.setOnClickListener(v -> showStudentStats(list));
        top.setOnClickListener(v -> showTopStats(list));
        anomalies.setOnClickListener(v -> showAnomalies(list));
        showQuestionStats(list);
        container.addView(root, match());
    }

    private void showQuestionStats(ListView list) {
        ArrayList<StatRow> rows = new ArrayList<>();
        List<Project.QuestionStat> stats = project.questionStats();
        for (int i = 0; i < stats.size(); i++) {
            Project.QuestionStat stat = stats.get(i);
            rows.add(new StatRow(stat.label, stat.summary() + (stat.review > 0 ? "  ·  待复核 " + stat.review : ""), stat.wrongRate() / 100.0, i));
        }
        list.setAdapter(new StatAdapter(rows));
        list.setOnItemClickListener((parent, view, position, id) -> showReviewQuestion(rows.get(position).targetIndex));
        list.setOnItemLongClickListener(null);
    }

    private void showStudentStats(ListView list) {
        ArrayList<StatRow> rows = new ArrayList<>();
        List<Project.StudentStat> stats = project.studentStats();
        for (int i = 0; i < stats.size(); i++) {
            Project.StudentStat stat = stats.get(i);
            rows.add(new StatRow(stat.name, stat.summary() + (stat.review > 0 ? "  ·  待复核 " + stat.review : ""), stat.total == 0 ? 0 : stat.wrong / (double) stat.total, i));
        }
        list.setAdapter(new StatAdapter(rows));
        list.setOnItemClickListener(null);
        list.setOnItemLongClickListener((parent, view, position, id) -> {
            renameStudent(rows.get(position).targetIndex);
            return true;
        });
    }

    private void showTopStats(ListView list) {
        ArrayList<StatRow> rows = new ArrayList<>();
        List<Project.QuestionStat> stats = project.errorTop10();
        for (int rank = 0; rank < stats.size(); rank++) {
            Project.QuestionStat stat = stats.get(rank);
            int questionIndex = findQuestionIndex(stat.questionId);
            rows.add(new StatRow("TOP " + (rank + 1) + " · " + stat.label,
                    String.format(Locale.CHINA, "错误 %d 人  ·  错误率 %.1f%%", stat.wrong, stat.wrongRate()),
                    stat.wrongRate() / 100.0, questionIndex));
        }
        list.setAdapter(new StatAdapter(rows));
        list.setOnItemClickListener((parent, view, position, id) -> showReviewQuestion(rows.get(position).targetIndex));
        list.setOnItemLongClickListener(null);
    }

    private void showAnomalies(ListView list) {
        ArrayList<StatRow> rows = new ArrayList<>();
        for (Project.Anomaly anomaly : project.anomalies()) {
            rows.add(new StatRow(anomaly.student + " · " + anomaly.question, anomaly.reason, 0.5, -1));
        }
        if (rows.isEmpty()) rows.add(new StatRow("没有待复核异常", "所有页面均完成自动判定", 0, -1));
        list.setAdapter(new StatAdapter(rows));
        list.setOnItemClickListener(null);
        list.setOnItemLongClickListener(null);
    }

    private void renameStudent(int pageIndex) {
        if (pageIndex < 0 || pageIndex >= project.pages.size()) return;
        Project.PageItem page = project.pages.get(pageIndex);
        EditText input = new EditText(this);
        input.setSingleLine(true);
        input.setText(page.studentName);
        input.selectAll();
        new AlertDialog.Builder(this)
                .setTitle("修改学生姓名")
                .setView(input)
                .setPositiveButton("保存", (dialog, which) -> {
                    String name = input.getText().toString().trim();
                    if (!name.isEmpty()) {
                        page.studentName = name;
                        saveQuietly();
                        showScreen(SCREEN_STATS);
                    }
                })
                .setNegativeButton("取消", null)
                .show();
    }

    private void showReviewQuestion(int questionIndex) {
        selectedReviewQuestion = clamp(questionIndex, 0, Math.max(0, project.questions.size() - 1));
        showScreen(SCREEN_REVIEW);
    }

    private void showReviewScreen(int questionIndex) {
        if (!project.analyzed || project.questions.isEmpty()) {
            showMessage("暂无可复核结果", "完成识别后可按题查看全班切片并点击改判。", "开始识别", this::startAnalysis);
            return;
        }
        selectedReviewQuestion = clamp(questionIndex, 0, project.questions.size() - 1);
        LinearLayout root = vertical(Gravity.TOP);
        Spinner spinner = new Spinner(this);
        ArrayList<String> labels = new ArrayList<>();
        for (Project.QuestionRegion region : project.questions) labels.add(region.label);
        ArrayAdapter<String> spinnerAdapter = new ArrayAdapter<>(this, android.R.layout.simple_spinner_dropdown_item, labels);
        spinner.setAdapter(spinnerAdapter);
        spinner.setSelection(selectedReviewQuestion);
        root.addView(spinner, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(48)));
        TextView hint = text("绿框=正确，红框=错误；点击任意学生切片即可人工改判，统计会立即更新。", 13, R.color.text_secondary, Typeface.NORMAL);
        hint.setPadding(0, dp(4), 0, dp(8));
        root.addView(hint);
        GridView grid = new GridView(this);
        grid.setNumColumns(2);
        grid.setHorizontalSpacing(dp(8));
        grid.setVerticalSpacing(dp(8));
        grid.setStretchMode(GridView.STRETCH_COLUMN_WIDTH);
        ReviewAdapter adapter = new ReviewAdapter(project.questions.get(selectedReviewQuestion));
        grid.setAdapter(adapter);
        grid.setOnItemClickListener((parent, view, position, id) -> {
            toggleDecision(position, adapter.question);
            adapter.notifyDataSetChanged();
        });
        root.addView(grid, weighted());
        spinner.setOnItemSelectedListener(new AdapterView.OnItemSelectedListener() {
            boolean first = true;
            @Override public void onItemSelected(AdapterView<?> parent, View view, int position, long id) {
                if (first) { first = false; return; }
                selectedReviewQuestion = position;
                showScreen(SCREEN_REVIEW);
            }
            @Override public void onNothingSelected(AdapterView<?> parent) { }
        });
        container.addView(root, match());
    }

    private void toggleDecision(int pageIndex, Project.QuestionRegion question) {
        if (pageIndex < 0 || pageIndex >= project.pages.size()) return;
        Project.PageItem page = project.pages.get(pageIndex);
        Project.Decision decision = project.getDecision(page.id, question.id);
        if (decision == null) {
            decision = new Project.Decision(page.id, question.id);
            decision.correct = true;
        }
        decision.correct = !decision.correct;
        decision.manual = true;
        decision.review = false;
        decision.confidence = 1f;
        decision.reason = decision.correct ? "教师人工改判为正确" : "教师人工改判为错误";
        project.putDecision(decision);
        saveQuietly();
        setBusy(false, page.studentName + " · " + question.label + " 已改为" + (decision.correct ? "正确" : "错误"), 100);
    }

    private void showMessage(String titleValue, String bodyValue, String actionValue, Runnable action) {
        LinearLayout root = vertical(Gravity.CENTER);
        TextView title = text(titleValue, 20, R.color.text_primary, Typeface.BOLD);
        TextView body = text(bodyValue, 14, R.color.text_secondary, Typeface.NORMAL);
        body.setGravity(Gravity.CENTER);
        body.setPadding(dp(20), dp(8), dp(20), dp(14));
        Button button = primaryButton(actionValue);
        button.setOnClickListener(v -> action.run());
        root.addView(title);
        root.addView(body);
        root.addView(button, new LinearLayout.LayoutParams(dp(210), dp(48)));
        container.addView(root, match());
    }

    private void setBusy(boolean busy, String message, int percent) {
        analyzing = busy && analyzing;
        statusText.setText(message);
        progress.setVisibility(busy ? View.VISIBLE : View.GONE);
        progress.setProgress(clamp(percent, 0, 100));
        cameraButton.setEnabled(!busy);
        importButton.setEnabled(!busy);
        analyzeButton.setEnabled(!busy);
        exportButton.setEnabled(!busy && project != null && project.analyzed);
        updateHeader();
    }

    private void postProgress(int taskGeneration, String message, int percent) {
        mainHandler.post(() -> {
            if (taskGeneration == generation) {
                statusText.setText(message);
                progress.setVisibility(View.VISIBLE);
                progress.setProgress(clamp(percent, 0, 100));
            }
        });
    }

    private void postError(int taskGeneration, String message) {
        mainHandler.post(() -> {
            if (taskGeneration != generation) return;
            analyzing = false;
            setBusy(false, message, 0);
            toast(message);
        });
    }

    private void updateHeader() {
        if (project == null) return;
        long bytes = store == null ? 0 : store.usedBytes();
        cacheSize.setText("占用 " + formatBytes(bytes));
        exportButton.setEnabled(!analyzing && project.analyzed);
        if (!analyzing && statusText.getText().toString().trim().isEmpty()) {
            statusText.setText(project.pages.isEmpty() ? "等待导入" : "已导入 " + project.pages.size() + " 张");
        }
    }

    private void updateNavigation() {
        Button[] buttons = new Button[]{navImport, navRegions, navStats, navReview};
        for (int i = 0; i < buttons.length; i++) {
            buttons[i].setTextColor(color(i == currentScreen ? R.color.brand : R.color.text_secondary));
            buttons[i].setTypeface(null, i == currentScreen ? Typeface.BOLD : Typeface.NORMAL);
        }
    }

    private String overallSummary() {
        int reviews = project.anomalies().size();
        return "共 " + project.pages.size() + " 名学生 · " + project.questions.size() + " 道题"
                + (reviews > 0 ? " · 建议复核 " + reviews + " 项" : " · 无待复核异常");
    }

    private int findQuestionIndex(String questionId) {
        for (int i = 0; i < project.questions.size(); i++) {
            if (project.questions.get(i).id.equals(questionId)) return i;
        }
        return 0;
    }

    private void renumberPages() {
        renumberPages(project);
    }

    private static void renumberPages(Project value) {
        for (int i = 0; i < value.pages.size(); i++) value.pages.get(i).order = i;
    }

    private void saveQuietly() {
        try {
            store.save(project);
        } catch (Exception error) {
            toast("保存失败：" + safeMessage(error));
        }
    }

    private void checkCancelled(int taskGeneration) throws CancelledException {
        if (cancelRequested || taskGeneration != generation || Thread.currentThread().isInterrupted()) {
            throw new CancelledException();
        }
    }

    private LinearLayout vertical(int gravity) {
        LinearLayout layout = new LinearLayout(this);
        layout.setOrientation(LinearLayout.VERTICAL);
        layout.setGravity(gravity);
        return layout;
    }

    private TextView text(String value, int sizeSp, int colorResource, int style) {
        TextView view = new TextView(this);
        view.setText(value);
        view.setTextSize(sizeSp);
        view.setTextColor(color(colorResource));
        view.setTypeface(null, style);
        return view;
    }

    private Button primaryButton(String value) {
        Button button = new Button(this);
        button.setText(value);
        button.setTextColor(Color.WHITE);
        button.setTextSize(14);
        button.setAllCaps(false);
        button.setGravity(Gravity.CENTER);
        button.setBackground(rounded(Color.rgb(36, 87, 230), 12, 0, 0));
        return button;
    }

    private Button secondaryButton(String value) {
        Button button = new Button(this);
        button.setText(value);
        button.setTextColor(color(R.color.brand_dark));
        button.setTextSize(13);
        button.setAllCaps(false);
        button.setGravity(Gravity.CENTER);
        button.setBackground(rounded(color(R.color.brand_soft), 12, 0, 0));
        return button;
    }

    private GradientDrawable rounded(int fill, int radiusDp, int strokeColor, int strokeDp) {
        GradientDrawable drawable = new GradientDrawable();
        drawable.setColor(fill);
        drawable.setCornerRadius(dp(radiusDp));
        if (strokeDp > 0) drawable.setStroke(dp(strokeDp), strokeColor);
        return drawable;
    }

    private LinearLayout.LayoutParams weighted() {
        return new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f);
    }

    private FrameLayout.LayoutParams match() {
        return new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT);
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }

    private int color(int resourceId) {
        return getResources().getColor(resourceId, getTheme());
    }

    private void toast(String value) {
        Toast.makeText(this, value, Toast.LENGTH_SHORT).show();
    }

    private static String safeMessage(Throwable error) {
        if (error == null) return "未知错误";
        String value = error.getMessage();
        return value == null || value.trim().isEmpty() ? error.getClass().getSimpleName() : value;
    }

    private static int clamp(int value, int minimum, int maximum) {
        return Math.max(minimum, Math.min(maximum, value));
    }

    private static String formatDuration(long milliseconds) {
        if (milliseconds < 60_000) return String.format(Locale.CHINA, "%.1f 秒", milliseconds / 1000.0);
        return String.format(Locale.CHINA, "%d 分 %.0f 秒", milliseconds / 60_000, (milliseconds % 60_000) / 1000.0);
    }

    private static String formatBytes(long bytes) {
        if (bytes < 1024 * 1024) return String.format(Locale.CHINA, "%.1f KB", bytes / 1024.0);
        return String.format(Locale.CHINA, "%.1f MB", bytes / (1024.0 * 1024.0));
    }

    private final class PageAdapter extends BaseAdapter {
        @Override public int getCount() { return project.pages.size(); }
        @Override public Object getItem(int position) { return project.pages.get(position); }
        @Override public long getItemId(int position) { return position; }

        @Override
        public View getView(int position, View convertView, ViewGroup parent) {
            LinearLayout row = convertView instanceof LinearLayout ? (LinearLayout) convertView : vertical(Gravity.CENTER_VERTICAL);
            row.removeAllViews();
            row.setPadding(dp(12), dp(10), dp(12), dp(10));
            Project.PageItem page = project.pages.get(position);
            TextView title = text((position + 1) + ". " + page.studentName, 15, R.color.text_primary, Typeface.BOLD);
            TextView subtitle = text(page.displayName + (page.isPdfPage() ? " · PDF" : "")
                    + (page.warning == null || page.warning.isEmpty() ? "" : " · " + page.warning), 12, R.color.text_secondary, Typeface.NORMAL);
            row.addView(title);
            row.addView(subtitle);
            return row;
        }
    }

    private static final class StatRow {
        final String title;
        final String subtitle;
        final double wrongRate;
        final int targetIndex;

        StatRow(String title, String subtitle, double wrongRate, int targetIndex) {
            this.title = title;
            this.subtitle = subtitle;
            this.wrongRate = wrongRate;
            this.targetIndex = targetIndex;
        }
    }

    private final class StatAdapter extends BaseAdapter {
        final ArrayList<StatRow> rows;
        StatAdapter(ArrayList<StatRow> rows) { this.rows = rows; }
        @Override public int getCount() { return rows.size(); }
        @Override public Object getItem(int position) { return rows.get(position); }
        @Override public long getItemId(int position) { return position; }

        @Override
        public View getView(int position, View convertView, ViewGroup parent) {
            StatRow data = rows.get(position);
            LinearLayout row = convertView instanceof LinearLayout ? (LinearLayout) convertView : vertical(Gravity.CENTER_VERTICAL);
            row.removeAllViews();
            row.setPadding(dp(14), dp(11), dp(14), dp(11));
            row.setBackground(rounded(Color.WHITE, 10, color(R.color.divider), 1));
            TextView title = text(data.title, 16, R.color.text_primary, Typeface.BOLD);
            TextView subtitle = text(data.subtitle, 13, R.color.text_secondary, Typeface.NORMAL);
            subtitle.setPadding(0, dp(4), 0, dp(6));
            ProgressBar bar = new ProgressBar(MainActivity.this, null, android.R.attr.progressBarStyleHorizontal);
            bar.setMax(1000);
            bar.setProgress((int) Math.round(Math.max(0, Math.min(1, data.wrongRate)) * 1000));
            row.addView(title);
            row.addView(subtitle);
            row.addView(bar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(4)));
            ListView.LayoutParams outer = new ListView.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            row.setLayoutParams(outer);
            return row;
        }
    }

    private final class ReviewAdapter extends BaseAdapter {
        final Project.QuestionRegion question;

        ReviewAdapter(Project.QuestionRegion question) { this.question = question; }
        @Override public int getCount() { return project.pages.size(); }
        @Override public Object getItem(int position) { return project.pages.get(position); }
        @Override public long getItemId(int position) { return position; }

        @Override
        public View getView(int position, View convertView, ViewGroup parent) {
            ReviewCell cell;
            if (convertView == null || !(convertView.getTag() instanceof ReviewCell)) {
                LinearLayout root = vertical(Gravity.TOP);
                root.setPadding(dp(4), dp(4), dp(4), dp(6));
                ImageView image = new ImageView(MainActivity.this);
                image.setScaleType(ImageView.ScaleType.CENTER_CROP);
                image.setBackgroundColor(Color.rgb(238, 240, 245));
                TextView label = text("", 12, R.color.text_primary, Typeface.BOLD);
                label.setPadding(dp(5), dp(5), dp(3), 0);
                root.addView(image, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(128)));
                root.addView(label);
                cell = new ReviewCell(root, image, label);
                root.setTag(cell);
                convertView = root;
            } else cell = (ReviewCell) convertView.getTag();

            Project.PageItem page = project.pages.get(position);
            Project.Decision decision = project.getDecision(page.id, question.id);
            boolean correct = decision == null || decision.correct;
            boolean review = decision == null || (decision.review && !decision.manual);
            cell.label.setText((position + 1) + ". " + page.studentName + " · "
                    + (correct ? "正确" : "错误") + (review ? "（复核）" : ""));
            int border = correct ? color(R.color.correct) : color(R.color.wrong);
            int fill = correct ? color(R.color.correct_soft) : color(R.color.wrong_soft);
            cell.root.setBackground(rounded(fill, 10, border, 2));
            String key = page.id + "|" + question.id;
            cell.image.setTag(key);
            Bitmap cached = thumbnailCache.get(key);
            if (cached != null && !cached.isRecycled()) cell.image.setImageBitmap(cached);
            else {
                cell.image.setImageDrawable(null);
                File preview = store.previewFile(page.id);
                thumbnailExecutor.execute(() -> {
                    Bitmap bitmap = ImagePipeline.loadQuestionPreview(preview, question, 360);
                    if (bitmap == null) return;
                    thumbnailCache.put(key, bitmap);
                    mainHandler.post(() -> {
                        if (key.equals(cell.image.getTag())) cell.image.setImageBitmap(bitmap);
                    });
                });
            }
            return convertView;
        }
    }

    private static final class ReviewCell {
        final LinearLayout root;
        final ImageView image;
        final TextView label;
        ReviewCell(LinearLayout root, ImageView image, TextView label) {
            this.root = root;
            this.image = image;
            this.label = label;
        }
    }

    private static final class CancelledException extends Exception { }
}
