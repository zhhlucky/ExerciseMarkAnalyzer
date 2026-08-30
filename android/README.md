# Android App / 安卓版

[中文](#中文) · [English](#english)

## 中文

这是“练习批改统计”的原生 Android 工程。应用只使用 Android 系统 API，不包含浏览器内核、云端 SDK、Python 或跨平台运行时。

### 手机端能力

- 调用系统相机竖版拍照；
- 从相册一次选择多张 JPG/JPEG/PNG，或导入 PDF；
- 最多 150 个学生页，PDF 自动逐页读取；
- 自动纠正 EXIF 方向、横竖方向、纸张四角、透视和轻微歪斜；
- 根据首张练习自动提出题区，支持增删和拖动蓝框；
- 逐题分析红、蓝和新增深色细笔迹中的勾、叉、圈、半勾、问号等；
- 每题统计、学生统计、TOP10、低置信异常和人工改判；
- 导出四工作表 `.xlsx`；
- “清空全部”删除当前成绩、相机原图、复核预览和后台缓存，恢复初始状态。

相册原图通过 Android 文档授权直接读取，不会在应用目录重复保存。应用仅缓存低清复核预览；相机拍摄的原图保存在当前批次中，并在“清空全部”时删除。相册原图和导出的 Excel 不会被清理。

### 构建

要求：JDK 17、Android SDK Platform 35、Build Tools 35.0.0。工程通过 `aapt2 + javac + d8 + zipalign + apksigner` 直接构建，不需要 Gradle。

```powershell
powershell -ExecutionPolicy Bypass -File .\build-apk.ps1 `
  -ToolRoot D:\AndroidBuildTools `
  -SdkRoot D:\AndroidBuildTools\android-sdk `
  -JavaHome D:\AndroidBuildTools\jdk\jdk-17
```

未设置发布签名环境变量时，脚本会在 `ToolRoot\signing` 生成仅供本地测试的开发密钥。发布签名必须通过 `EXERCISEMARK_KEYSTORE`、`EXERCISEMARK_KEY_ALIAS`、`EXERCISEMARK_STORE_PASSWORD`、`EXERCISEMARK_KEY_PASSWORD` 提供，密钥不能提交到仓库。

输出：

```text
android\dist\ExerciseMarkAnalyzer-Android.apk
android\dist\练习批改统计-安卓版.apk
dist\ExerciseMarkAnalyzer-Android.apk
dist\练习批改统计-安卓版.apk
```

最低 Android 8.0（API 26），目标 Android 15（API 35）。APK 不申请网络权限。

## English

This is the native Android implementation of Exercise Mark Analyzer. It uses Android system APIs only—no browser engine, cloud SDK, Python runtime, or cross-platform framework.

It supports system-camera capture, multi-select JPG/JPEG/PNG import, page-by-page PDF import, up to 150 student pages, orientation and perspective correction, editable question regions, red/blue/dark thin-mark analysis, statistics, manual correction, four-sheet XLSX export, and complete in-app cache cleanup.

Gallery originals are read through Android's document authorization and are not duplicated. Low-resolution review previews and app-camera originals are stored only for the current batch. “Clear all” deletes those app-owned files and results, but never deletes gallery originals or exported workbooks.

Build with JDK 17, Android SDK Platform 35, and Build Tools 35.0.0 using the PowerShell command above. The script uses a local development key when release-signing environment variables are absent. Keep all production keystores outside the repository.

Minimum Android version: Android 8.0 / API 26. Target: Android 15 / API 35. The APK requests no network permission.
