package com.exercisemark.mobile.ui;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.RectF;
import android.util.AttributeSet;
import android.view.GestureDetector;
import android.view.MotionEvent;
import android.view.View;

import com.exercisemark.mobile.model.Project;

import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.List;
import java.util.UUID;

/** Editable blue question rectangles over the corrected first page. */
public final class QuestionEditorView extends View {
    public interface OnRegionsChangedListener {
        void onRegionsChanged(int count, int selectedIndex);
    }

    private final Paint imagePaint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
    private final Paint regionPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint labelPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF imageRect = new RectF();
    private final ArrayList<Project.QuestionRegion> regions = new ArrayList<>();
    private final GestureDetector gestures;
    private Bitmap pageBitmap;
    private int selected = -1;
    private int dragMode;
    private float lastX;
    private float lastY;
    private OnRegionsChangedListener listener;

    public QuestionEditorView(Context context) {
        this(context, null);
    }

    public QuestionEditorView(Context context, AttributeSet attrs) {
        super(context, attrs);
        setBackgroundColor(Color.rgb(232, 235, 241));
        setFocusable(true);
        regionPaint.setStrokeWidth(dp(2));
        labelPaint.setColor(Color.WHITE);
        labelPaint.setTextSize(dp(13));
        labelPaint.setFakeBoldText(true);
        gestures = new GestureDetector(context, new GestureDetector.SimpleOnGestureListener() {
            @Override public boolean onDown(MotionEvent event) { return true; }

            @Override public boolean onDoubleTap(MotionEvent event) {
                float[] normalized = normalizedPoint(event.getX(), event.getY());
                if (normalized != null) addRegionAt(normalized[1]);
                return true;
            }
        });
    }

    public void setPageBitmap(Bitmap bitmap) {
        this.pageBitmap = bitmap;
        updateImageRect(getWidth(), getHeight());
        invalidate();
    }

    public void setRegions(List<Project.QuestionRegion> values) {
        regions.clear();
        for (Project.QuestionRegion value : values) regions.add(value.copy());
        sortAndRelabel();
        selected = regions.isEmpty() ? -1 : 0;
        notifyChanged();
        invalidate();
    }

    public ArrayList<Project.QuestionRegion> getRegions() {
        ArrayList<Project.QuestionRegion> value = new ArrayList<>();
        for (Project.QuestionRegion region : regions) value.add(region.copy());
        return value;
    }

    public Project.QuestionRegion getSelectedRegion() {
        return selected >= 0 && selected < regions.size() ? regions.get(selected) : null;
    }

    public void setOnRegionsChangedListener(OnRegionsChangedListener listener) {
        this.listener = listener;
    }

    public void addRegion() {
        float center;
        if (selected >= 0 && selected < regions.size()) {
            Project.QuestionRegion current = regions.get(selected);
            center = Math.min(0.95f, current.bottom + 0.035f);
        } else center = 0.5f;
        addRegionAt(center);
    }

    public void deleteSelected() {
        if (selected < 0 || selected >= regions.size()) return;
        regions.remove(selected);
        selected = Math.min(selected, regions.size() - 1);
        sortAndRelabel();
        notifyChanged();
        invalidate();
    }

    public void splitSelected() {
        if (selected < 0 || selected >= regions.size()) return;
        Project.QuestionRegion current = regions.get(selected);
        float middle = (current.top + current.bottom) * 0.5f;
        if (current.bottom - current.top < 0.07f) return;
        Project.QuestionRegion lower = current.copy();
        lower.id = UUID.randomUUID().toString();
        lower.top = middle;
        current.bottom = middle;
        regions.add(lower);
        sortAndRelabel();
        selected = regions.indexOf(lower);
        notifyChanged();
        invalidate();
    }

    public void makeWholePage() {
        regions.clear();
        Project.QuestionRegion region = new Project.QuestionRegion();
        region.left = 0.018f;
        region.top = 0.018f;
        region.right = 0.982f;
        region.bottom = 0.982f;
        region.label = "第1题";
        regions.add(region);
        selected = 0;
        notifyChanged();
        invalidate();
    }

    public void setSelectedLabel(String label) {
        Project.QuestionRegion region = getSelectedRegion();
        if (region == null || label == null || label.trim().isEmpty()) return;
        region.label = label.trim();
        region.autoLabel = false;
        notifyChanged();
        invalidate();
    }

    @Override
    protected void onSizeChanged(int width, int height, int oldWidth, int oldHeight) {
        updateImageRect(width, height);
    }

    @Override
    protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        if (pageBitmap == null || pageBitmap.isRecycled() || imageRect.isEmpty()) return;
        canvas.drawBitmap(pageBitmap, null, imageRect, imagePaint);
        for (int i = 0; i < regions.size(); i++) {
            Project.QuestionRegion region = regions.get(i);
            RectF box = toViewRect(region);
            boolean active = i == selected;
            regionPaint.setStyle(Paint.Style.FILL);
            regionPaint.setColor(active ? Color.argb(38, 255, 143, 32) : Color.argb(28, 36, 87, 230));
            canvas.drawRect(box, regionPaint);
            regionPaint.setStyle(Paint.Style.STROKE);
            regionPaint.setStrokeWidth(active ? dp(3) : dp(2));
            regionPaint.setColor(active ? Color.rgb(244, 120, 22) : Color.rgb(36, 87, 230));
            canvas.drawRect(box, regionPaint);
            drawLabel(canvas, box, region.label, active);
            if (active) drawHandles(canvas, box);
        }
    }

    @Override
    public boolean onTouchEvent(MotionEvent event) {
        gestures.onTouchEvent(event);
        if (pageBitmap == null || imageRect.isEmpty()) return true;
        float[] point = normalizedPoint(event.getX(), event.getY());
        if (event.getActionMasked() == MotionEvent.ACTION_DOWN) {
            if (point == null) return true;
            selected = hitTest(point[0], point[1]);
            dragMode = selected < 0 ? 0 : hitMode(regions.get(selected), point[0], point[1]);
            lastX = point[0];
            lastY = point[1];
            notifyChanged();
            invalidate();
            return true;
        }
        if (event.getActionMasked() == MotionEvent.ACTION_MOVE && selected >= 0 && point != null) {
            Project.QuestionRegion region = regions.get(selected);
            float dx = point[0] - lastX;
            float dy = point[1] - lastY;
            if (dragMode == 2) region.top = Math.min(region.bottom - 0.02f, clamp(point[1], 0f, 1f));
            else if (dragMode == 3) region.bottom = Math.max(region.top + 0.02f, clamp(point[1], 0f, 1f));
            else if (dragMode == 4) region.left = Math.min(region.right - 0.02f, clamp(point[0], 0f, 1f));
            else if (dragMode == 5) region.right = Math.max(region.left + 0.02f, clamp(point[0], 0f, 1f));
            else {
                float width = region.right - region.left;
                float height = region.bottom - region.top;
                region.left = clamp(region.left + dx, 0f, 1f - width);
                region.right = region.left + width;
                region.top = clamp(region.top + dy, 0f, 1f - height);
                region.bottom = region.top + height;
            }
            region.normalize();
            lastX = point[0];
            lastY = point[1];
            notifyChanged();
            invalidate();
            return true;
        }
        if (event.getActionMasked() == MotionEvent.ACTION_UP || event.getActionMasked() == MotionEvent.ACTION_CANCEL) {
            sortAndRelabel();
            dragMode = 0;
            notifyChanged();
            invalidate();
            return true;
        }
        return true;
    }

    private void addRegionAt(float centerY) {
        Project.QuestionRegion region = new Project.QuestionRegion();
        region.id = UUID.randomUUID().toString();
        region.left = 0.018f;
        region.right = 0.982f;
        region.top = clamp(centerY - 0.055f, 0f, 0.89f);
        region.bottom = clamp(centerY + 0.055f, region.top + 0.03f, 1f);
        regions.add(region);
        sortAndRelabel();
        selected = regions.indexOf(region);
        notifyChanged();
        invalidate();
    }

    private void sortAndRelabel() {
        Project.QuestionRegion selectedRegion = getSelectedRegion();
        Collections.sort(regions, new Comparator<Project.QuestionRegion>() {
            @Override public int compare(Project.QuestionRegion a, Project.QuestionRegion b) {
                int column = Integer.compare(a.column, b.column);
                return column != 0 ? column : Float.compare(a.top, b.top);
            }
        });
        for (int i = 0; i < regions.size(); i++) {
            Project.QuestionRegion region = regions.get(i);
            if (region.autoLabel) region.label = "第" + (i + 1) + "题";
        }
        if (selectedRegion != null) selected = regions.indexOf(selectedRegion);
    }

    private int hitTest(float x, float y) {
        for (int i = regions.size() - 1; i >= 0; i--) {
            Project.QuestionRegion region = regions.get(i);
            if (x >= region.left && x <= region.right && y >= region.top && y <= region.bottom) return i;
        }
        return -1;
    }

    private int hitMode(Project.QuestionRegion region, float x, float y) {
        float xTolerance = dp(16) / Math.max(1f, imageRect.width());
        float yTolerance = dp(16) / Math.max(1f, imageRect.height());
        if (Math.abs(y - region.top) <= yTolerance) return 2;
        if (Math.abs(y - region.bottom) <= yTolerance) return 3;
        if (Math.abs(x - region.left) <= xTolerance) return 4;
        if (Math.abs(x - region.right) <= xTolerance) return 5;
        return 1;
    }

    private void updateImageRect(int viewWidth, int viewHeight) {
        imageRect.setEmpty();
        if (pageBitmap == null || viewWidth <= 0 || viewHeight <= 0) return;
        float scale = Math.min(viewWidth / (float) pageBitmap.getWidth(), viewHeight / (float) pageBitmap.getHeight());
        float width = pageBitmap.getWidth() * scale;
        float height = pageBitmap.getHeight() * scale;
        float left = (viewWidth - width) * 0.5f;
        float top = (viewHeight - height) * 0.5f;
        imageRect.set(left, top, left + width, top + height);
    }

    private RectF toViewRect(Project.QuestionRegion region) {
        return new RectF(
                imageRect.left + region.left * imageRect.width(),
                imageRect.top + region.top * imageRect.height(),
                imageRect.left + region.right * imageRect.width(),
                imageRect.top + region.bottom * imageRect.height());
    }

    private float[] normalizedPoint(float viewX, float viewY) {
        if (!imageRect.contains(viewX, viewY)) return null;
        return new float[]{
                clamp((viewX - imageRect.left) / imageRect.width(), 0f, 1f),
                clamp((viewY - imageRect.top) / imageRect.height(), 0f, 1f)
        };
    }

    private void drawLabel(Canvas canvas, RectF box, String label, boolean active) {
        String text = label == null || label.isEmpty() ? "题区" : label;
        float padding = dp(7);
        float textWidth = labelPaint.measureText(text);
        float labelHeight = dp(25);
        float top = Math.max(imageRect.top, box.top - labelHeight);
        regionPaint.setStyle(Paint.Style.FILL);
        regionPaint.setColor(active ? Color.rgb(244, 120, 22) : Color.rgb(36, 87, 230));
        canvas.drawRoundRect(new RectF(box.left, top, box.left + textWidth + padding * 2, top + labelHeight), dp(5), dp(5), regionPaint);
        canvas.drawText(text, box.left + padding, top + labelHeight - dp(7), labelPaint);
    }

    private void drawHandles(Canvas canvas, RectF box) {
        regionPaint.setStyle(Paint.Style.FILL);
        regionPaint.setColor(Color.WHITE);
        float radius = dp(5);
        canvas.drawCircle(box.centerX(), box.top, radius, regionPaint);
        canvas.drawCircle(box.centerX(), box.bottom, radius, regionPaint);
        canvas.drawCircle(box.left, box.centerY(), radius, regionPaint);
        canvas.drawCircle(box.right, box.centerY(), radius, regionPaint);
        regionPaint.setStyle(Paint.Style.STROKE);
        regionPaint.setStrokeWidth(dp(2));
        regionPaint.setColor(Color.rgb(244, 120, 22));
        canvas.drawCircle(box.centerX(), box.top, radius, regionPaint);
        canvas.drawCircle(box.centerX(), box.bottom, radius, regionPaint);
        canvas.drawCircle(box.left, box.centerY(), radius, regionPaint);
        canvas.drawCircle(box.right, box.centerY(), radius, regionPaint);
    }

    private void notifyChanged() {
        if (listener != null) listener.onRegionsChanged(regions.size(), selected);
    }

    private float dp(float value) {
        return value * getResources().getDisplayMetrics().density;
    }

    private static float clamp(float value, float minimum, float maximum) {
        return Math.max(minimum, Math.min(maximum, value));
    }
}
