namespace TouchMeNot.Services;

public static class Localizer
{
    public static readonly HashSet<string> SupportedThemes = new(StringComparer.Ordinal)
    {
        "light",
        "dark",
        "catppuccin-latte",
        "catppuccin-frappe",
        "catppuccin-macchiato",
        "catppuccin-mocha",
        "citrus-light",
        "citrus-dark",
        "tokyo-night",
        "rose-pine"
    };

    public static readonly HashSet<string> SupportedLanguages = new(StringComparer.Ordinal)
    {
        "zh-CN",
        "zh-TW",
        "en",
        "ja"
    };

    public static string NormalizeTheme(string? theme)
    {
        if (string.Equals(theme, "citrus", StringComparison.OrdinalIgnoreCase))
        {
            return "citrus-light";
        }

        return !string.IsNullOrWhiteSpace(theme) && SupportedThemes.Contains(theme)
            ? theme
            : "light";
    }

    public static string NormalizeLanguage(string? language)
    {
        return !string.IsNullOrWhiteSpace(language) && SupportedLanguages.Contains(language)
            ? language
            : "zh-CN";
    }

    public static string Get(string? language, string key)
    {
        var lang = NormalizeLanguage(language);
        if (Table.TryGetValue(lang, out var dict) && dict.TryGetValue(key, out var val))
        {
            return val;
        }

        if (Table["zh-CN"].TryGetValue(key, out var fallback))
        {
            return fallback;
        }

        return key;
    }

    public static string Format(string? language, string key, params object[] args)
    {
        return string.Format(Get(language, key), args);
    }

    public static (string MainBgHex, string LockBgHex) GetNativeBackgroundHex(string? theme)
    {
        return NormalizeTheme(theme) switch
        {
            "dark" => ("#111316", "#0D0F12"),
            "catppuccin-latte" => ("#E6E9EF", "#DCE0E8"),
            "catppuccin-frappe" => ("#292C3C", "#232634"),
            "catppuccin-macchiato" => ("#1E2030", "#181926"),
            "catppuccin-mocha" => ("#181825", "#11111B"),
            "citrus-light" => ("#F5F2EA", "#1B1917"),
            "citrus-dark" => ("#1F1E1C", "#171614"),
            "tokyo-night" => ("#1A1B26", "#15161E"),
            "rose-pine" => ("#191724", "#151320"),
            _ => ("#F4F5F6", "#111316")
        };
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Table = new(StringComparer.Ordinal)
    {
        ["zh-CN"] = new()
        {
            ["tray.open"] = "打开 TouchMeNot",
            ["tray.relockAll"] = "全部重新锁定",
            ["tray.quit"] = "退出",
            ["dialog.selectApp"] = "选择应用程序",
            ["dialog.exeFilter"] = "应用程序 (*.exe)|*.exe",
            ["quit.title"] = "退出 TouchMeNot",
            ["hello.status.available"] = "可用",
            ["hello.status.device_not_present"] = "无生物识别设备",
            ["hello.status.not_configured"] = "未在系统中配置",
            ["hello.status.disabled_by_policy"] = "受系统策略禁用",
            ["hello.status.device_busy"] = "设备正忙",
            ["hello.status.unavailable"] = "当前系统不支持",
            ["hello.status.unknown"] = "不可用",
            ["hello.prompt.openSelf"] = "验证身份以打开 TouchMeNot",
            ["hello.prompt.enable"] = "启用 Windows Hello 解锁",
            ["hello.prompt.quit"] = "验证身份以退出 TouchMeNot",
            ["hello.prompt.unlockApp"] = "解锁 {0}",
            ["hello.result.verified"] = "已验证",
            ["hello.result.canceled"] = "已取消验证",
            ["hello.result.device_not_present"] = "未检测到 Windows Hello 设备",
            ["hello.result.not_configured"] = "尚未配置 Windows Hello",
            ["hello.result.disabled_by_policy"] = "Windows Hello 已被策略禁用",
            ["hello.result.device_busy"] = "验证设备正忙",
            ["hello.result.retries_exhausted"] = "重试次数已用尽",
            ["hello.result.failed"] = "验证未通过",
            ["hello.result.error"] = "验证失败：{0}",
            ["hello.waiting"] = "等待 Windows Hello 验证",
            ["hello.unavailablePrefix"] = "Windows Hello 不可用：{0}",
            ["hello.notEnabled"] = "未启用 Windows Hello",
            ["phone.status.available"] = "可用",
            ["phone.status.unavailable"] = "未检测到 HelloBridge",
            ["phone.prompt.openSelf"] = "打开 TouchMeNot",
            ["phone.prompt.enable"] = "启用手机解锁",
            ["phone.prompt.quit"] = "退出 TouchMeNot",
            ["phone.prompt.unlockApp"] = "解锁 {0}",
            ["phone.result.verified"] = "已验证",
            ["phone.result.canceled"] = "已取消验证",
            ["phone.result.denied"] = "手机验证未通过或已超时",
            ["phone.result.not_configured"] = "HelloBridge 尚未配对手机",
            ["phone.result.unsupported"] = "当前 HelloBridge 版本不支持，请更新",
            ["phone.result.unavailable"] = "未检测到 HelloBridge 服务",
            ["phone.result.untrusted"] = "HelloBridge 服务身份异常，已拒绝",
            ["phone.result.error"] = "手机验证出错",
            ["phone.waiting"] = "请在手机上确认",
            ["phone.notEnabled"] = "未启用手机解锁",
            ["err.authRequired"] = "请先验证身份",
            ["err.pwdAlreadySet"] = "已设置解锁密码",
            ["err.pwdTooShort"] = "密码长度至少 4 位",
            ["err.newPwdTooShort"] = "新密码长度至少 4 位",
            ["err.pwdWrong"] = "密码错误",
            ["err.currentPwdWrong"] = "当前密码错误",
            ["err.invalidParam"] = "参数无效",
            ["lock.defaultAppName"] = "受保护应用"
        },
        ["zh-TW"] = new()
        {
            ["tray.open"] = "開啟 TouchMeNot",
            ["tray.relockAll"] = "全部重新鎖定",
            ["tray.quit"] = "結束",
            ["dialog.selectApp"] = "選擇應用程式",
            ["dialog.exeFilter"] = "應用程式 (*.exe)|*.exe",
            ["quit.title"] = "結束 TouchMeNot",
            ["hello.status.available"] = "可用",
            ["hello.status.device_not_present"] = "無生物辨識裝置",
            ["hello.status.not_configured"] = "未於系統中設定",
            ["hello.status.disabled_by_policy"] = "受系統原則停用",
            ["hello.status.device_busy"] = "裝置忙碌中",
            ["hello.status.unavailable"] = "目前系統不支援",
            ["hello.status.unknown"] = "無法使用",
            ["hello.prompt.openSelf"] = "驗證身分以開啟 TouchMeNot",
            ["hello.prompt.enable"] = "啟用 Windows Hello 解鎖",
            ["hello.prompt.quit"] = "驗證身分以結束 TouchMeNot",
            ["hello.prompt.unlockApp"] = "解鎖 {0}",
            ["hello.result.verified"] = "已驗證",
            ["hello.result.canceled"] = "已取消驗證",
            ["hello.result.device_not_present"] = "未偵測到 Windows Hello 裝置",
            ["hello.result.not_configured"] = "尚未設定 Windows Hello",
            ["hello.result.disabled_by_policy"] = "Windows Hello 已被原則停用",
            ["hello.result.device_busy"] = "驗證裝置忙碌中",
            ["hello.result.retries_exhausted"] = "重試次數已用盡",
            ["hello.result.failed"] = "驗證未通過",
            ["hello.result.error"] = "驗證失敗：{0}",
            ["hello.waiting"] = "等待 Windows Hello 驗證",
            ["hello.unavailablePrefix"] = "Windows Hello 無法使用：{0}",
            ["hello.notEnabled"] = "未啟用 Windows Hello",
            ["phone.status.available"] = "可用",
            ["phone.status.unavailable"] = "未偵測到 HelloBridge",
            ["phone.prompt.openSelf"] = "開啟 TouchMeNot",
            ["phone.prompt.enable"] = "啟用手機解鎖",
            ["phone.prompt.quit"] = "結束 TouchMeNot",
            ["phone.prompt.unlockApp"] = "解鎖 {0}",
            ["phone.result.verified"] = "已驗證",
            ["phone.result.canceled"] = "已取消驗證",
            ["phone.result.denied"] = "手機驗證未通過或已逾時",
            ["phone.result.not_configured"] = "HelloBridge 尚未配對手機",
            ["phone.result.unsupported"] = "目前的 HelloBridge 版本不支援，請更新",
            ["phone.result.unavailable"] = "未偵測到 HelloBridge 服務",
            ["phone.result.untrusted"] = "HelloBridge 服務身分異常，已拒絕",
            ["phone.result.error"] = "手機驗證發生錯誤",
            ["phone.waiting"] = "請在手機上確認",
            ["phone.notEnabled"] = "未啟用手機解鎖",
            ["err.authRequired"] = "請先驗證身分",
            ["err.pwdAlreadySet"] = "已設定解鎖密碼",
            ["err.pwdTooShort"] = "密碼長度至少 4 位",
            ["err.newPwdTooShort"] = "新密碼長度至少 4 位",
            ["err.pwdWrong"] = "密碼錯誤",
            ["err.currentPwdWrong"] = "目前密碼錯誤",
            ["err.invalidParam"] = "參數無效",
            ["lock.defaultAppName"] = "受保護應用程式"
        },
        ["en"] = new()
        {
            ["tray.open"] = "Open TouchMeNot",
            ["tray.relockAll"] = "Lock All Now",
            ["tray.quit"] = "Quit",
            ["dialog.selectApp"] = "Select Application",
            ["dialog.exeFilter"] = "Applications (*.exe)|*.exe",
            ["quit.title"] = "Quit TouchMeNot",
            ["hello.status.available"] = "Available",
            ["hello.status.device_not_present"] = "No biometric device",
            ["hello.status.not_configured"] = "Not set up in Windows",
            ["hello.status.disabled_by_policy"] = "Disabled by policy",
            ["hello.status.device_busy"] = "Device busy",
            ["hello.status.unavailable"] = "Not supported",
            ["hello.status.unknown"] = "Unavailable",
            ["hello.prompt.openSelf"] = "Verify identity to open TouchMeNot",
            ["hello.prompt.enable"] = "Enable Windows Hello unlock",
            ["hello.prompt.quit"] = "Verify identity to quit TouchMeNot",
            ["hello.prompt.unlockApp"] = "Unlock {0}",
            ["hello.result.verified"] = "Verified",
            ["hello.result.canceled"] = "Canceled",
            ["hello.result.device_not_present"] = "Windows Hello device not found",
            ["hello.result.not_configured"] = "Windows Hello is not configured",
            ["hello.result.disabled_by_policy"] = "Windows Hello is disabled by policy",
            ["hello.result.device_busy"] = "Verification device is busy",
            ["hello.result.retries_exhausted"] = "Too many attempts",
            ["hello.result.failed"] = "Verification failed",
            ["hello.result.error"] = "Verification error: {0}",
            ["hello.waiting"] = "Waiting for Windows Hello",
            ["hello.unavailablePrefix"] = "Windows Hello unavailable: {0}",
            ["hello.notEnabled"] = "Windows Hello is disabled",
            ["phone.status.available"] = "Available",
            ["phone.status.unavailable"] = "HelloBridge not found",
            ["phone.prompt.openSelf"] = "Open TouchMeNot",
            ["phone.prompt.enable"] = "Enable phone unlock",
            ["phone.prompt.quit"] = "Quit TouchMeNot",
            ["phone.prompt.unlockApp"] = "Unlock {0}",
            ["phone.result.verified"] = "Verified",
            ["phone.result.canceled"] = "Canceled",
            ["phone.result.denied"] = "Phone verification failed or timed out",
            ["phone.result.not_configured"] = "No phone is paired with HelloBridge",
            ["phone.result.unsupported"] = "This HelloBridge version is not supported, please update",
            ["phone.result.unavailable"] = "HelloBridge service not found",
            ["phone.result.untrusted"] = "HelloBridge service could not be trusted",
            ["phone.result.error"] = "Phone verification error",
            ["phone.waiting"] = "Confirm on your phone",
            ["phone.notEnabled"] = "Phone unlock is disabled",
            ["err.authRequired"] = "Verification required",
            ["err.pwdAlreadySet"] = "Password is already set",
            ["err.pwdTooShort"] = "Password must be at least 4 characters",
            ["err.newPwdTooShort"] = "New password must be at least 4 characters",
            ["err.pwdWrong"] = "Incorrect password",
            ["err.currentPwdWrong"] = "Current password is incorrect",
            ["err.invalidParam"] = "Invalid parameters",
            ["lock.defaultAppName"] = "Protected App"
        },
        ["ja"] = new()
        {
            ["tray.open"] = "TouchMeNot を開く",
            ["tray.relockAll"] = "すべて再ロック",
            ["tray.quit"] = "終了",
            ["dialog.selectApp"] = "アプリケーションを選択",
            ["dialog.exeFilter"] = "アプリケーション (*.exe)|*.exe",
            ["quit.title"] = "TouchMeNot を終了",
            ["hello.status.available"] = "利用可能",
            ["hello.status.device_not_present"] = "生体認証デバイスなし",
            ["hello.status.not_configured"] = "Windows で未設定",
            ["hello.status.disabled_by_policy"] = "ポリシーにより無効",
            ["hello.status.device_busy"] = "デバイスが使用中",
            ["hello.status.unavailable"] = "非対応",
            ["hello.status.unknown"] = "利用不可",
            ["hello.prompt.openSelf"] = "本人確認して TouchMeNot を開く",
            ["hello.prompt.enable"] = "Windows Hello ロック解除を有効にする",
            ["hello.prompt.quit"] = "本人確認して TouchMeNot を終了",
            ["hello.prompt.unlockApp"] = "{0} のロックを解除",
            ["hello.result.verified"] = "認証完了",
            ["hello.result.canceled"] = "キャンセルされました",
            ["hello.result.device_not_present"] = "Windows Hello デバイスが見つかりません",
            ["hello.result.not_configured"] = "Windows Hello が設定されていません",
            ["hello.result.disabled_by_policy"] = "Windows Hello はポリシーで無効です",
            ["hello.result.device_busy"] = "認証デバイスが使用中です",
            ["hello.result.retries_exhausted"] = "試行回数の上限に達しました",
            ["hello.result.failed"] = "認証に失敗しました",
            ["hello.result.error"] = "認証エラー：{0}",
            ["hello.waiting"] = "Windows Hello 認証を待機中",
            ["hello.unavailablePrefix"] = "Windows Hello は利用できません：{0}",
            ["hello.notEnabled"] = "Windows Hello は無効です",
            ["phone.status.available"] = "利用可能",
            ["phone.status.unavailable"] = "HelloBridge が見つかりません",
            ["phone.prompt.openSelf"] = "TouchMeNot を開く",
            ["phone.prompt.enable"] = "スマホでのロック解除を有効にする",
            ["phone.prompt.quit"] = "TouchMeNot を終了",
            ["phone.prompt.unlockApp"] = "{0} のロックを解除",
            ["phone.result.verified"] = "認証完了",
            ["phone.result.canceled"] = "キャンセルされました",
            ["phone.result.denied"] = "スマホでの認証に失敗したか、時間切れです",
            ["phone.result.not_configured"] = "HelloBridge にスマホがペアリングされていません",
            ["phone.result.unsupported"] = "この HelloBridge は未対応です。更新してください",
            ["phone.result.unavailable"] = "HelloBridge サービスが見つかりません",
            ["phone.result.untrusted"] = "HelloBridge サービスを信頼できないため拒否しました",
            ["phone.result.error"] = "スマホ認証でエラーが発生しました",
            ["phone.waiting"] = "スマホで確認してください",
            ["phone.notEnabled"] = "スマホでのロック解除は無効です",
            ["err.authRequired"] = "本人確認が必要です",
            ["err.pwdAlreadySet"] = "パスワードは設定済みです",
            ["err.pwdTooShort"] = "パスワードは 4 文字以上で入力してください",
            ["err.newPwdTooShort"] = "新しいパスワードは 4 文字以上で入力してください",
            ["err.pwdWrong"] = "パスワードが正しくありません",
            ["err.currentPwdWrong"] = "現在のパスワードが正しくありません",
            ["err.invalidParam"] = "無効なパラメータです",
            ["lock.defaultAppName"] = "保護対象アプリ"
        }
    };
}
