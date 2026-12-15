#include <windows.h>
#include <commctrl.h>
#include <shlobj.h>
#include <objbase.h>
#include <shobjidl.h>
#include <dwmapi.h>
#include <shellapi.h>
#include <strsafe.h>

#pragma comment(lib, "comctl32.lib")
#pragma comment(lib, "dwmapi.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "gdi32.lib")

#define IDI_APPICON 101
#define IDR_PAYLOAD 201

#define IDC_CHK_AUTOSTART 1001
#define IDC_BTN_INSTALL   1002
#define IDC_BTN_CLOSE     1003
#define IDC_STATUS_TEXT   1004

namespace {

constexpr wchar_t AppName[] = L"Tasukuba";
constexpr wchar_t AppVersion[] = L"1.0.0";
constexpr wchar_t Publisher[] = L"Louan";
constexpr wchar_t RunKey[] = L"Software\\Microsoft\\Windows\\CurrentVersion\\Run";
constexpr wchar_t UninstallKey[] = L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Tasukuba";

HFONT g_titleFont = nullptr;
HFONT g_bodyFont = nullptr;
HBRUSH g_bgBrush = nullptr;
HWND g_chkAutostart = nullptr;
HWND g_btnInstall = nullptr;
HWND g_statusText = nullptr;
HICON g_appIcon = nullptr;
bool g_busy = false;

bool GetInstallDir(wchar_t (&out)[MAX_PATH])
{
    wchar_t* localAppData = nullptr;
    if (FAILED(SHGetKnownFolderPath(FOLDERID_LocalAppData, 0, nullptr, &localAppData)))
        return false;
    HRESULT hr = StringCchPrintfW(out, MAX_PATH, L"%ls\\Programs\\Tasukuba", localAppData);
    CoTaskMemFree(localAppData);
    return SUCCEEDED(hr);
}

bool GetStartMenuLinkPath(wchar_t (&out)[MAX_PATH])
{
    wchar_t* programs = nullptr;
    if (FAILED(SHGetKnownFolderPath(FOLDERID_Programs, 0, nullptr, &programs)))
        return false;
    HRESULT hr = StringCchPrintfW(out, MAX_PATH, L"%ls\\Tasukuba.lnk", programs);
    CoTaskMemFree(programs);
    return SUCCEEDED(hr);
}

int RunHidden(const wchar_t* cmdLine)
{
    wchar_t buf[1024]{};
    StringCchCopyW(buf, ARRAYSIZE(buf), cmdLine);

    STARTUPINFOW si{};
    si.cb = sizeof(si);
    si.dwFlags = STARTF_USESHOWWINDOW;
    si.wShowWindow = SW_HIDE;

    PROCESS_INFORMATION pi{};
    if (!CreateProcessW(nullptr, buf, nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi))
        return -1;

    WaitForSingleObject(pi.hProcess, 120000);
    DWORD exitCode = 1;
    GetExitCodeProcess(pi.hProcess, &exitCode);
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return static_cast<int>(exitCode);
}

bool HasDotNet10Desktop()
{
    wchar_t pattern[MAX_PATH]{};
    ExpandEnvironmentStringsW(L"%ProgramFiles%\\dotnet\\shared\\Microsoft.WindowsDesktop.App\\10.*", pattern, MAX_PATH);
    WIN32_FIND_DATAW fd{};
    HANDLE h = FindFirstFileW(pattern, &fd);
    if (h != INVALID_HANDLE_VALUE) {
        FindClose(h);
        return true;
    }
    return false;
}

bool CreateShortcut(const wchar_t* lnkPath, const wchar_t* targetPath, const wchar_t* workDir)
{
    IShellLinkW* psl = nullptr;
    if (FAILED(CoCreateInstance(CLSID_ShellLink, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&psl))))
        return false;

    psl->SetPath(targetPath);
    psl->SetWorkingDirectory(workDir);
    psl->SetIconLocation(targetPath, 0);
    psl->SetDescription(L"Minimal Windows 11 taskbar monitor, weather, Recycle Bin & launcher");

    IPersistFile* ppf = nullptr;
    bool ok = false;
    if (SUCCEEDED(psl->QueryInterface(IID_PPV_ARGS(&ppf)))) {
        ok = SUCCEEDED(ppf->Save(lnkPath, TRUE));
        ppf->Release();
    }
    psl->Release();
    return ok;
}

bool ExtractPayloadZip(const wchar_t* zipPath)
{
    HRSRC res = FindResourceW(nullptr, MAKEINTRESOURCEW(IDR_PAYLOAD), RT_RCDATA);
    if (!res) return false;
    HGLOBAL loaded = LoadResource(nullptr, res);
    if (!loaded) return false;
    const void* data = LockResource(loaded);
    DWORD size = SizeofResource(nullptr, res);
    if (!data || size == 0) return false;

    HANDLE f = CreateFileW(zipPath, GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE) return false;
    DWORD written = 0;
    BOOL ok = WriteFile(f, data, size, &written, nullptr) && written == size;
    CloseHandle(f);
    return ok != FALSE;
}

void PerformUninstall(bool silent)
{
    RunHidden(L"taskkill /IM Tasukuba.exe /F");
    Sleep(300);

    RegDeleteKeyValueW(HKEY_CURRENT_USER, RunKey, AppName);
    RegDeleteTreeW(HKEY_CURRENT_USER, UninstallKey);

    wchar_t lnk[MAX_PATH]{};
    if (GetStartMenuLinkPath(lnk))
        DeleteFileW(lnk);

    wchar_t installDir[MAX_PATH]{};
    if (GetInstallDir(installDir)) {
        wchar_t cmd[1024]{};
        StringCchPrintfW(cmd, ARRAYSIZE(cmd),
                         L"cmd.exe /c \"timeout /t 1 /nobreak >nul & rmdir /s /q \"%ls\"\"", installDir);
        STARTUPINFOW si{};
        si.cb = sizeof(si);
        si.dwFlags = STARTF_USESHOWWINDOW;
        si.wShowWindow = SW_HIDE;
        PROCESS_INFORMATION pi{};
        if (CreateProcessW(nullptr, cmd, nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi)) {
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
        }
    }

    if (!silent) {
        MessageBoxW(nullptr, L"Tasukuba успешно удалена.", AppName, MB_OK | MB_ICONINFORMATION);
    }
}

void DoInstall(HWND hwnd)
{
    if (g_busy) return;
    g_busy = true;
    EnableWindow(g_btnInstall, FALSE);
    SetWindowTextW(g_statusText, L"Подготовка установки…");

    wchar_t installDir[MAX_PATH]{};
    if (!GetInstallDir(installDir)) {
        SetWindowTextW(g_statusText, L"Ошибка определения папки установки.");
        EnableWindow(g_btnInstall, TRUE);
        g_busy = false;
        return;
    }

    if (!HasDotNet10Desktop()) {
        SetWindowTextW(g_statusText, L"Установка .NET 10 Desktop Runtime…");
        int rc = RunHidden(L"winget install Microsoft.DotNet.DesktopRuntime.10 --silent --accept-package-agreements --accept-source-agreements");
        if (rc != 0 && !HasDotNet10Desktop()) {
            MessageBoxW(hwnd,
                        L"Для работы Tasukuba требуется .NET 10 Desktop Runtime (x64).\nУстановите его и повторите запуск.",
                        AppName, MB_OK | MB_ICONWARNING);
            EnableWindow(g_btnInstall, TRUE);
            g_busy = false;
            return;
        }
    }

    SetWindowTextW(g_statusText, L"Остановка запущенного процесса…");
    RunHidden(L"taskkill /IM Tasukuba.exe /F");
    Sleep(350);

    SHCreateDirectoryExW(nullptr, installDir, nullptr);

    wchar_t tempDir[MAX_PATH]{};
    GetTempPathW(MAX_PATH, tempDir);
    wchar_t zipPath[MAX_PATH]{};
    StringCchPrintfW(zipPath, MAX_PATH, L"%lsTasukubaPayload_%lu.zip", tempDir, GetCurrentProcessId());

    SetWindowTextW(g_statusText, L"Распаковка файлов…");
    if (!ExtractPayloadZip(zipPath)) {
        SetWindowTextW(g_statusText, L"Ошибка распаковки встроенного архива.");
        EnableWindow(g_btnInstall, TRUE);
        g_busy = false;
        return;
    }

    wchar_t psCmd[1536]{};
    StringCchPrintfW(psCmd, ARRAYSIZE(psCmd),
                     L"powershell.exe -NoProfile -ExecutionPolicy Bypass -Command \"Expand-Archive -Path '%ls' -DestinationPath '%ls' -Force\"",
                     zipPath, installDir);
    int unzipRc = RunHidden(psCmd);
    DeleteFileW(zipPath);

    wchar_t exePath[MAX_PATH]{};
    StringCchPrintfW(exePath, MAX_PATH, L"%ls\\Tasukuba.exe", installDir);
    if (unzipRc != 0 || GetFileAttributesW(exePath) == INVALID_FILE_ATTRIBUTES) {
        SetWindowTextW(g_statusText, L"Не удалось распаковать Tasukuba.");
        EnableWindow(g_btnInstall, TRUE);
        g_busy = false;
        return;
    }

    // Copy self as uninstaller inside installDir
    wchar_t selfPath[MAX_PATH]{};
    GetModuleFileNameW(nullptr, selfPath, MAX_PATH);
    wchar_t uninstallerPath[MAX_PATH]{};
    StringCchPrintfW(uninstallerPath, MAX_PATH, L"%ls\\TasukubaUninstall.exe", installDir);
    CopyFileW(selfPath, uninstallerPath, FALSE);

    // Start Menu shortcut
    wchar_t lnkPath[MAX_PATH]{};
    if (GetStartMenuLinkPath(lnkPath))
        CreateShortcut(lnkPath, exePath, installDir);

    // Register Installed Apps (HKCU\...\Uninstall\Tasukuba)
    HKEY hKey = nullptr;
    if (RegCreateKeyExW(HKEY_CURRENT_USER, UninstallKey, 0, nullptr, 0, KEY_SET_VALUE, nullptr, &hKey, nullptr) == ERROR_SUCCESS) {
        auto setStr = [&](const wchar_t* name, const wchar_t* val) {
            RegSetValueExW(hKey, name, 0, REG_SZ, reinterpret_cast<const BYTE*>(val),
                           static_cast<DWORD>((lstrlenW(val) + 1) * sizeof(wchar_t)));
        };
        wchar_t uninstallCmd[MAX_PATH + 32]{};
        StringCchPrintfW(uninstallCmd, ARRAYSIZE(uninstallCmd), L"\"%ls\" /uninstall", uninstallerPath);
        setStr(L"DisplayName", AppName);
        setStr(L"DisplayVersion", AppVersion);
        setStr(L"Publisher", Publisher);
        setStr(L"InstallLocation", installDir);
        setStr(L"DisplayIcon", exePath);
        setStr(L"UninstallString", uninstallCmd);
        DWORD one = 1;
        RegSetValueExW(hKey, L"NoModify", 0, REG_DWORD, reinterpret_cast<const BYTE*>(&one), sizeof(one));
        RegSetValueExW(hKey, L"NoRepair", 0, REG_DWORD, reinterpret_cast<const BYTE*>(&one), sizeof(one));
        RegCloseKey(hKey);
    }

    // Autostart
    if (SendMessageW(g_chkAutostart, BM_GETCHECK, 0, 0) == BST_CHECKED) {
        HKEY runKey = nullptr;
        if (RegCreateKeyExW(HKEY_CURRENT_USER, RunKey, 0, nullptr, 0, KEY_SET_VALUE, nullptr, &runKey, nullptr) == ERROR_SUCCESS) {
            wchar_t runCmd[MAX_PATH + 4]{};
            StringCchPrintfW(runCmd, ARRAYSIZE(runCmd), L"\"%ls\"", exePath);
            RegSetValueExW(runKey, AppName, 0, REG_SZ, reinterpret_cast<const BYTE*>(runCmd),
                           static_cast<DWORD>((lstrlenW(runCmd) + 1) * sizeof(wchar_t)));
            RegCloseKey(runKey);
        }
    } else {
        RegDeleteKeyValueW(HKEY_CURRENT_USER, RunKey, AppName);
    }

    SetWindowTextW(g_statusText, L"Готово! Запуск Tasukuba…");
    ShellExecuteW(nullptr, L"open", exePath, nullptr, installDir, SW_SHOWNORMAL);
    PostMessageW(hwnd, WM_CLOSE, 0, 0);
}

LRESULT CALLBACK WndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
{
    switch (msg) {
    case WM_CREATE: {
        BOOL dark = TRUE;
        DwmSetWindowAttribute(hwnd, 20, &dark, sizeof(dark));

        g_bgBrush = CreateSolidBrush(RGB(31, 34, 39));
        g_titleFont = CreateFontW(-19, 0, 0, 0, FW_SEMIBOLD, FALSE, FALSE, FALSE,
                                  DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
                                  CLEARTYPE_QUALITY, DEFAULT_PITCH, L"Segoe UI");
        g_bodyFont = CreateFontW(-13, 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE,
                                 DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
                                 CLEARTYPE_QUALITY, DEFAULT_PITCH, L"Segoe UI");

        g_appIcon = static_cast<HICON>(LoadImageW(
            GetModuleHandleW(nullptr), MAKEINTRESOURCEW(IDI_APPICON), IMAGE_ICON, 48, 48, 0));

        HWND ico = CreateWindowW(L"STATIC", nullptr, WS_CHILD | WS_VISIBLE | SS_ICON,
                                 24, 22, 48, 48, hwnd, nullptr, nullptr, nullptr);
        SendMessageW(ico, STM_SETICON, reinterpret_cast<WPARAM>(g_appIcon), 0);

        HWND title = CreateWindowW(L"STATIC", L"Tasukuba v1.0.0", WS_CHILD | WS_VISIBLE,
                                   86, 22, 300, 26, hwnd, nullptr, nullptr, nullptr);
        SendMessageW(title, WM_SETFONT, reinterpret_cast<WPARAM>(g_titleFont), TRUE);

        HWND sub = CreateWindowW(L"STATIC", L"Минималистичный монитор панели задач Windows 11",
                                 WS_CHILD | WS_VISIBLE, 86, 50, 340, 20, hwnd, nullptr, nullptr, nullptr);
        SendMessageW(sub, WM_SETFONT, reinterpret_cast<WPARAM>(g_bodyFont), TRUE);

        g_chkAutostart = CreateWindowW(L"BUTTON", L"Запускать вместе с Windows",
                                       WS_CHILD | WS_VISIBLE | BS_AUTOCHECKBOX,
                                       24, 92, 320, 24, hwnd, reinterpret_cast<HMENU>(IDC_CHK_AUTOSTART), nullptr, nullptr);
        SendMessageW(g_chkAutostart, WM_SETFONT, reinterpret_cast<WPARAM>(g_bodyFont), TRUE);
        SendMessageW(g_chkAutostart, BM_SETCHECK, BST_CHECKED, 0);

        g_statusText = CreateWindowW(L"STATIC", L"Установка в %LocalAppData%\\Programs\\Tasukuba",
                                     WS_CHILD | WS_VISIBLE, 24, 128, 390, 20, hwnd,
                                     reinterpret_cast<HMENU>(IDC_STATUS_TEXT), nullptr, nullptr);
        SendMessageW(g_statusText, WM_SETFONT, reinterpret_cast<WPARAM>(g_bodyFont), TRUE);

        g_btnInstall = CreateWindowW(L"BUTTON", L"Установить", WS_CHILD | WS_VISIBLE | BS_DEFPUSHBUTTON,
                                     214, 166, 110, 32, hwnd, reinterpret_cast<HMENU>(IDC_BTN_INSTALL), nullptr, nullptr);
        SendMessageW(g_btnInstall, WM_SETFONT, reinterpret_cast<WPARAM>(g_bodyFont), TRUE);

        HWND btnClose = CreateWindowW(L"BUTTON", L"Отмена", WS_CHILD | WS_VISIBLE | BS_PUSHBUTTON,
                                      334, 166, 90, 32, hwnd, reinterpret_cast<HMENU>(IDC_BTN_CLOSE), nullptr, nullptr);
        SendMessageW(btnClose, WM_SETFONT, reinterpret_cast<WPARAM>(g_bodyFont), TRUE);
        return 0;
    }
    case WM_CTLCOLORSTATIC:
    case WM_CTLCOLORBTN: {
        HDC hdc = reinterpret_cast<HDC>(wParam);
        SetTextColor(hdc, RGB(238, 240, 244));
        SetBkColor(hdc, RGB(31, 34, 39));
        return reinterpret_cast<LRESULT>(g_bgBrush);
    }
    case WM_COMMAND:
        if (LOWORD(wParam) == IDC_BTN_INSTALL) {
            DoInstall(hwnd);
        } else if (LOWORD(wParam) == IDC_BTN_CLOSE) {
            PostMessageW(hwnd, WM_CLOSE, 0, 0);
        }
        return 0;
    case WM_DESTROY:
        if (g_titleFont) DeleteObject(g_titleFont);
        if (g_bodyFont) DeleteObject(g_bodyFont);
        if (g_bgBrush) DeleteObject(g_bgBrush);
        if (g_appIcon) DestroyIcon(g_appIcon);
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wParam, lParam);
}

} // namespace

int WINAPI wWinMain(HINSTANCE hInst, HINSTANCE, PWSTR cmdLine, int nCmdShow)
{
    CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);

    if (cmdLine && wcsstr(cmdLine, L"/uninstall")) {
        int res = MessageBoxW(nullptr, L"Удалить Tasukuba с компьютера?", AppName, MB_YESNO | MB_ICONQUESTION);
        if (res == IDYES) {
            PerformUninstall(false);
        }
        CoUninitialize();
        return 0;
    }

    WNDCLASSW wc{};
    wc.lpfnWndProc = WndProc;
    wc.hInstance = hInst;
    wc.hIcon = LoadIconW(hInst, MAKEINTRESOURCEW(IDI_APPICON));
    wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    wc.hbrBackground = CreateSolidBrush(RGB(31, 34, 39));
    wc.lpszClassName = L"TasukubaSetupWindow";
    RegisterClassW(&wc);

    RECT rc{0, 0, 450, 218};
    AdjustWindowRect(&rc, WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU, FALSE);
    int w = rc.right - rc.left;
    int h = rc.bottom - rc.top;
    int x = (GetSystemMetrics(SM_CXSCREEN) - w) / 2;
    int y = (GetSystemMetrics(SM_CYSCREEN) - h) / 2;

    HWND hwnd = CreateWindowW(wc.lpszClassName, L"Установка Tasukuba",
                              WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU,
                              x, y, w, h, nullptr, nullptr, hInst, nullptr);
    ShowWindow(hwnd, nCmdShow);
    UpdateWindow(hwnd);

    MSG msg{};
    while (GetMessageW(&msg, nullptr, 0, 0) > 0) {
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }

    CoUninitialize();
    return 0;
}
