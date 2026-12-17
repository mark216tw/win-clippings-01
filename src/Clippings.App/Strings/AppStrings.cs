using System.Globalization;
using System.Resources;
using Clippings.Core.Models;

namespace Clippings.App.Strings;

public static class AppStrings
{
    private static readonly ResourceManager Resources = new("Clippings.App.Strings.Resources", typeof(AppStrings).Assembly);

    private static string Get(string key, string fallback)
        => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? fallback;

    public static string AppName => Get("AppName", "Clippings 剪貼簿");
    public static string WorkspaceTitle => Get("WorkspaceTitle", "擷圖");
    public static string WorkspaceEmpty => Get("WorkspaceEmpty", "還沒有擷圖，按 Ctrl+Shift+X 或下方按鈕開始。");
    public static string WorkspaceCloseAll => Get("WorkspaceCloseAll", "全部關閉");
    public static string WorkspaceCloseTab => Get("WorkspaceCloseTab", "關閉頁籤");
    public static string WorkspaceRenameTab => Get("WorkspaceRenameTab", "重新命名");
    public static string WorkspaceOpenFileLocation => Get("WorkspaceOpenFileLocation", "開啟檔案位置");
    public static string WorkspaceSaveAll => Get("WorkspaceSaveAll", "另存全部未儲存頁籤");
    public static string WorkspaceTabName => Get("WorkspaceTabName", "頁籤名稱");
    public static string PreviousImage => Get("PreviousImage", "上一張");
    public static string NextImage => Get("NextImage", "下一張");
    public static string ColorCopiedFormat => Get("ColorCopiedFormat", "已複製色碼 {0}");
    public static string SavedAllTabsFormat => Get("SavedAllTabsFormat", "已儲存 {0} 個頁籤至 {1}");
    public static string NoUnsavedTabs => Get("NoUnsavedTabs", "目前沒有未儲存的頁籤。");
    public static string WorkspaceRestoreTab => Get("WorkspaceRestoreTab", "復原");
    public static string WorkspaceRestoreAll => Get("WorkspaceRestoreAll", "復原全部");
    public static string WorkspaceRestoreLimitReached => Get("WorkspaceRestoreLimitReached", "頁籤已達上限，無法復原。");
    public static string WorkspaceToastDismiss => Get("WorkspaceToastDismiss", "關閉通知");
    public static string WorkspaceImageMissing => Get("WorkspaceImageMissing", "找不到這張圖片的內容，頁籤已關閉。");
    public static string WorkspaceTabLimitReached => Get("WorkspaceTabLimitReached", "頁籤已達 20 個上限，請先關閉頁籤再新增。");
    public static string SettingsTitle => Get("SettingsTitle", "設定");
    public static string ThemeSystem => Get("ThemeSystem", "跟隨系統");
    public static string ThemeLight => Get("ThemeLight", "淺色");
    public static string ThemeDark => Get("ThemeDark", "深色");
    public static string ThemeWarmPaper => Get("ThemeWarmPaper", "暖色紙張");
    public static string ThemeSoftSage => Get("ThemeSoftSage", "柔和鼠尾草");
    public static string ThemeDuskBlue => Get("ThemeDuskBlue", "午夜藍");
    public static string ThemeDuskPurple => Get("ThemeDuskPurple", "暮紫");
    public static string ThemeInkGreenNight => Get("ThemeInkGreenNight", "墨綠夜");
    public static string ThemeMistBlueMorning => Get("ThemeMistBlueMorning", "霧藍晨光");
    public static string CaptureRegion => Get("CaptureRegion", "區域擷取");
    public static string CaptureFullScreen => Get("CaptureFullScreen", "全螢幕");
    public static string CaptureDelayed => Get("CaptureDelayed", "延遲擷取");
    public static string CaptureWindow => Get("CaptureWindow", "視窗擷取");
    public static string CaptureScrolling => Get("CaptureScrolling", "長截圖");
    public static string CaptureScrollingToolTip => Get("CaptureScrollingToolTip", "框選捲動區域並自動向下捲動拼接長圖（按 Esc 提早結束）");
    public static string ScreenAnnotation => Get("ScreenAnnotation", "螢幕標註");
    public static string ScreenAnnotationToolTip => Get("ScreenAnnotationToolTip", "開始螢幕標註");
    public static string StopScreenAnnotation => Get("StopScreenAnnotation", "結束標註");
    public static string StopScreenAnnotationToolTip => Get("StopScreenAnnotationToolTip", "結束目前的螢幕標註");
    public static string ExitApp => Get("ExitApp", "結束");
    public static string ExitAppToolTip => Get("ExitAppToolTip", "完全結束 Clippings（含系統匣常駐）");
    public static string ExitAppDescription => Get("ExitAppDescription", "關閉視窗只會縮到系統匣；結束會完全結束 Clippings。");
    public static string ExitBlockedByRecording => Get("ExitBlockedByRecording", "目前正在錄影，請先停止錄影，再結束 Clippings。");
    public static string StartWindowRecording => Get("StartWindowRecording", "選擇視窗錄影");
    public static string StartRegionRecording => Get("StartRegionRecording", "區域錄影");
    public static string StartFullScreenRecording => Get("StartFullScreenRecording", "全螢幕錄影");
    public static string RecordingFullScreen => Get("RecordingFullScreen", "全螢幕");
    public static string StopRecording => Get("StopRecording", "停止錄影");
    public static string PauseRecording => Get("PauseRecording", "暫停錄影");
    public static string ResumeRecording => Get("ResumeRecording", "繼續錄影");
    public static string RecordingPausedStatus => Get("RecordingPausedStatus", "已暫停");
    public static string OpenLastRecording => Get("OpenLastRecording", "開啟上次錄影");
    public static string OpenRecordingFolder => Get("OpenRecordingFolder", "開啟錄影資料夾");
    public static string CaptureCursor => Get("CaptureCursor", "擷取滑鼠游標");
    public static string CaptureCursorToolTip => Get("CaptureCursorToolTip", "開啟後所有截圖模式都會包含滑鼠游標（預設關閉）");
    public static string RegionCopyToolTip => Get("RegionCopyToolTip", "複製框選範圍到剪貼簿 (Ctrl+C)");
    public static string RegionPinToolTip => Get("RegionPinToolTip", "將框選範圍釘選到螢幕 (P)");
    public static string RegionOcrToolTip => Get("RegionOcrToolTip", "離線辨識框選範圍中的文字 (O)");
    public static string RegionConfirmToolTip => Get("RegionConfirmToolTip", "確定並在 Clippings 編輯器中開啟 (Enter)");
    public static string RegionCancelToolTip => Get("RegionCancelToolTip", "清除選取範圍，回到框選前狀態 (Esc)");
    public static string RegionCaptureHint => Get("RegionCaptureHint", "拖曳選擇範圍；按住 Shift 拖曳為正方形；按 C 複製色碼；選取後可用方向鍵微調　·　Ctrl+C 複製　·　P 釘選　·　O 辨識文字　·　Enter 確定　·　Esc 取消");
    public static string ActionPin => Get("ActionPin", "釘選");
    public static string PinToScreenToolTip => Get("PinToScreenToolTip", "釘選到螢幕（浮動置頂顯示；裁切選取時僅釘選選取範圍）");
    public static string PinWindowTitle => Get("PinWindowTitle", "釘選圖片");
    public static string PinResetSize => Get("PinResetSize", "還原原始大小 (Ctrl+0)");
    public static string PinKeepOnTop => Get("PinKeepOnTop", "維持最上層顯示");
    public static string PinTopmostOn => Get("PinTopmostOn", "已釘選最上層");
    public static string PinTopmostOff => Get("PinTopmostOff", "已取消最上層");
    public static string PinClose => Get("PinClose", "關閉釘選");
    public static string PinCloseAll => Get("PinCloseAll", "關閉全部釘選");
    public static string ActionOcr => Get("ActionOcr", "辨識文字");
    public static string OcrToolTip => Get("OcrToolTip", "離線辨識圖片中的文字（裁切選取時僅辨識選取範圍）");
    public static string ToolBlur => Get("ToolBlur", "高斯模糊");
    public static string ToolBlurToolTip => Get("ToolBlurToolTip", "高斯模糊 (B)");
    public static string ToolSpotlight => Get("ToolSpotlight", "聚光燈");
    public static string ToolSpotlightToolTip => Get("ToolSpotlightToolTip", "聚光燈反暗 (S)");
    public static string ToolFillStyle => Get("ToolFillStyle", "填色／文字底色");
    public static string ToolFillStyleToolTip => Get("ToolFillStyleToolTip", "切換矩形／橢圓半透明填色與文字對比底色");
    public static string ToolFontFamily => Get("ToolFontFamily", "文字字型");
    public static string ToolFontFamilyToolTip => Get("ToolFontFamilyToolTip", "選擇文字註解字型（繁體中文字型排在最上方）");
    public static string ToolFontBold => Get("ToolFontBold", "粗體");
    public static string ToolFontBoldToolTip => Get("ToolFontBoldToolTip", "切換文字註解粗體");
    public static string ActionResize => Get("ActionResize", "調整大小");
    public static string ResizeToolTip => Get("ResizeToolTip", "調整圖片像素尺寸");
    public static string ResizeDialogTitle => Get("ResizeDialogTitle", "調整圖片大小");
    public static string ResizeWidthLabel => Get("ResizeWidthLabel", "寬度 (px)");
    public static string ResizeHeightLabel => Get("ResizeHeightLabel", "高度 (px)");
    public static string ResizeKeepAspect => Get("ResizeKeepAspect", "保持長寬比");
    public static string ResizeOriginalFileSize => Get("ResizeOriginalFileSize", "調整前檔案大小");
    public static string ResizeResizedFileSize => Get("ResizeResizedFileSize", "調整後檔案大小");
    public static string ResizeCalculating => Get("ResizeCalculating", "計算中…");
    public static string OcrDialogTitle => Get("OcrDialogTitle", "文字辨識結果（離線 OCR）");
    public static string OcrLanguageLabel => Get("OcrLanguageLabel", "辨識語言");
    public static string OcrCopyAll => Get("OcrCopyAll", "複製全部");
    public static string ActionClose => Get("ActionClose", "關閉");
    public static string OcrRecognizing => Get("OcrRecognizing", "正在辨識文字…");
    public static string OcrNoTextFound => Get("OcrNoTextFound", "未辨識到任何文字。");
    public static string OcrCopiedToClipboard => Get("OcrCopiedToClipboard", "已完成辨識並複製到剪貼簿。");
    public static string OcrCompleted => Get("OcrCompleted", "辨識完成。");
    public static string OcrFailedPrefix => Get("OcrFailedPrefix", "文字辨識失敗：");
    public static string ActionUndo => Get("ActionUndo", "復原");
    public static string ActionRedo => Get("ActionRedo", "重做");
    public static string ActionFitWindow => Get("ActionFitWindow", "符合視窗");
    public static string ActionActualPixels => Get("ActionActualPixels", "1:1");
    public static string ActualPixelsToolTip => Get("ActualPixelsToolTip", "原始像素 100%（圖片 1 像素對應螢幕 1 像素）");
    public static string PixelZoomToolTipFormat => Get("PixelZoomToolTipFormat", "邏輯縮放：{0:0}%｜實際像素縮放：{1:0}%");
    public static string UndoToolTip => Get("UndoToolTip", "復原 (Ctrl+Z)");
    public static string RedoToolTip => Get("RedoToolTip", "重做 (Ctrl+Y)");
    public static string FitWindowToolTip => Get("FitWindowToolTip", "縮放至符合視窗 (Ctrl+0)");
    public static string ActionCut => Get("ActionCut", "剪下");
    public static string ActionCopy => Get("ActionCopy", "複製");
    public static string CopyToolTip => Get("CopyToolTip", "複製到剪貼簿 (Ctrl+C)；裁切選取時僅複製選取範圍");
    public static string ActionPaste => Get("ActionPaste", "貼上");
    public static string ActionSelectAll => Get("ActionSelectAll", "全選");
    public static string ActionEdit => Get("ActionEdit", "編輯");
    public static string ActionSave => Get("ActionSave", "儲存");
    public static string ActionSaveAs => Get("ActionSaveAs", "另存新檔");
    public static string SaveAsToolTip => Get("SaveAsToolTip", "另存圖檔 (Ctrl+Shift+S)");
    public static string ActionOpenImage => Get("ActionOpenImage", "開啟圖檔");
    public static string OpenImageToolTip => Get("OpenImageToolTip", "開啟圖檔：從剪貼簿或檔案加入新頁籤");
    public static string OpenFromClipboard => Get("OpenFromClipboard", "從剪貼簿開啟");
    public static string OpenFromFile => Get("OpenFromFile", "開啟檔案…");
    public static string OpenImageClipboardEmpty => Get("OpenImageClipboardEmpty", "剪貼簿中沒有可開啟的圖片。");
    public static string OpenImageFileFilter => Get("OpenImageFileFilter", "影像檔 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|所有檔案 (*.*)|*.*");
    public static string ActionConfirm => Get("ActionConfirm", "確定");
    public static string ActionCancel => Get("ActionCancel", "取消");
    public static string ActionDelete => Get("ActionDelete", "刪除");
    public static string ActionDeleteAll => Get("ActionDeleteAll", "刪除全部");
    public static string ToolPan => Get("ToolPan", "平移");
    public static string ToolPanToolTip => Get("ToolPanToolTip", "平移（或按滑鼠右鍵）");
    public static string ToolPen => Get("ToolPen", "畫筆");
    public static string ToolHighlighter => Get("ToolHighlighter", "螢光筆");
    public static string ToolText => Get("ToolText", "文字");
    public static string ToolNumber => Get("ToolNumber", "編號");
    public static string ToolLine => Get("ToolLine", "直線");
    public static string ToolArrow => Get("ToolArrow", "箭頭");
    public static string ToolRectangle => Get("ToolRectangle", "矩形");
    public static string ToolEllipse => Get("ToolEllipse", "橢圓");
    public static string ToolEraser => Get("ToolEraser", "橡皮擦");
    public static string ToolEraserToolTip => Get("ToolEraserToolTip", "橡皮擦：拖曳擦除碰到的註解");
    public static string ToolCrop => Get("ToolCrop", "裁切");
    public static string ToolCropToolTip => Get("ToolCropToolTip", "裁切圖片，確認後才套用");
    public static string RotateRight => Get("RotateRight", "右轉");
    public static string RotateRightToolTip => Get("RotateRightToolTip", "右轉 90 度（註解將合併）");
    public static string RotateLeft => Get("RotateLeft", "左轉");
    public static string RotateLeftToolTip => Get("RotateLeftToolTip", "左轉 90 度（註解將合併）");
    public static string FlipVertical => Get("FlipVertical", "垂直翻轉");
    public static string FlipVerticalToolTip => Get("FlipVerticalToolTip", "垂直翻轉（上下鏡像，註解將合併）");
    public static string FlipHorizontal => Get("FlipHorizontal", "水平翻轉");
    public static string FlipHorizontalToolTip => Get("FlipHorizontalToolTip", "水平翻轉（左右鏡像，註解將合併）");
    public static string ActionTransform => Get("ActionTransform", "影像變換");
    public static string TransformToolTip => Get("TransformToolTip", "影像變換：旋轉、翻轉與調整大小");
    public static string ActionMoreTools => Get("ActionMoreTools", "更多操作");
    public static string MoreToolsToolTip => Get("MoreToolsToolTip", "更多操作：辨識文字、釘選到螢幕與符合視窗");
    public static string SettingsSaved => Get("SettingsSaved", "設定已儲存。");
    public static string InvalidHotkey => Get("InvalidHotkey", "快捷鍵格式不正確，請使用例如 Ctrl+Shift+X。");
    public static string HotkeyInUse => Get("HotkeyInUse", "快捷鍵已被其他程式佔用，請改用其他組合。");
    public static string CaptureFailed => Get("CaptureFailed", "擷取失敗，請稍後再試。");
    public static string ClipboardCopied => Get("ClipboardCopied", "已複製到剪貼簿。");
    public static string ClipboardCopiedSelection => Get("ClipboardCopiedSelection", "已複製選取範圍到剪貼簿。");
    public static string ClipboardCopyFailed => Get("ClipboardCopyFailed", "複製失敗，剪貼簿可能被其他程式佔用。");
    public static string Saved => Get("Saved", "已儲存。");
    public static string AutoSaveFailed => Get("AutoSaveFailed", "擷取已完成，但自動存檔失敗。");
    public static string CommandLineForwardFailed => Get("CommandLineForwardFailed", "無法連線到執行中的 Clippings 剪貼簿，指令未送出。");
    public static string RecordingStarted => Get("RecordingStarted", "已開始錄影。");
    public static string RecordingUnsupported => Get("RecordingUnsupported", "此 Windows 版本或顯示環境不支援螢幕錄影。");
    public static string RecordingTargetUnavailable => Get("RecordingTargetUnavailable", "所選視窗已無法錄製，請重新選擇。");
    public static string RecordingMonitorUnavailable => Get("RecordingMonitorUnavailable", "找不到可錄製的螢幕。");
    public static string RecordingResizeWarning => Get("RecordingResizeWarning", "錄影開始後若調整所選視窗大小或將視窗最小化，錄影會自動停止。");
    public static string RecordingTrayToolTip => Get("RecordingTrayToolTip", "Clippings 剪貼簿（正在錄影）");
    public static string RecordingTrayToolTipPaused => Get("RecordingTrayToolTipPaused", "Clippings 剪貼簿（錄影已暫停）");
    public static string UiLanguageLabel => Get("UiLanguageLabel", "介面語言（重啟後完整套用）");
    public static string UiLanguageSystem => Get("UiLanguageSystem", "跟隨系統");

    public static string CommandLineUsage => """
        Clippings 剪貼簿 命令列參數

          Clippings.App.New.exe [參數]

          --show              顯示主視窗
          --capture-region    區域擷取
          --capture-full      全螢幕擷取
          --capture-monitor   目前螢幕擷取
          --capture-window    目前視窗擷取
          --annotate          開關螢幕標註模式
          --output <路徑>     將擷取結果直接儲存至指定路徑
          --wait              等待擷取完成後輸出檔案路徑
          --autostart         開機啟動時不顯示主視窗
          --help              顯示此說明
        """;

    public static string FormatWorkspaceTabTitle(int number) => $"擷圖 {number}";

    public static string FormatWorkspaceTabClosed(string title) => $"已關閉「{title}」";

    public static string FormatWorkspaceAllTabsClosed(int count) => $"已關閉所有頁籤（{count} 個）";

    public static string FormatWorkspaceTempSaveFailed(string message)
        => $"自動暫存失敗：{message}";

    public static string FormatInvalidCommandLineArgument(string argument)
        => $"無法辨識或重複的參數：{argument}";

    public static string FormatRecordingSaved(string path, RecordingStopReason reason)
    {
        var detail = reason switch
        {
            RecordingStopReason.TargetClosed => "目標視窗已關閉，錄影已自動停止。",
            RecordingStopReason.TargetResized => "目標視窗尺寸已改變，錄影已自動停止。",
            RecordingStopReason.TargetMinimized => "目標視窗已最小化，錄影已自動停止。",
            _ => "錄影已儲存。",
        };
        return $"{detail}{Environment.NewLine}{path}";
    }

    public static string FormatRecordingFailed(string message)
        => $"錄影失敗：{message}";

    public static string FormatOpenRecordingFailed(string message)
        => $"無法開啟錄影：{message}";

    public static string FormatOpenImageFailed(string message)
        => $"無法開啟圖檔：{message}";

    public static string FormatSize(int width, int height) => $"{width} × {height}";
}

