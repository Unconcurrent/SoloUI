#define WIN32_LEAN_AND_MEAN
#include <Windows.h>
#include <TlHelp32.h>
#include <ShlObj.h>
#include <propkey.h>
#include <propvarutil.h>
#include <wrl/client.h>
#include <cstdio>
#include <cwchar>
#include <filesystem>
#include <string>

namespace {
namespace fs = std::filesystem;
using Microsoft::WRL::ComPtr;
constexpr auto appId = L"SoloUI.SoloTerm";
constexpr auto launchAdmission = L"Global\\SoloTerm.Update.LaunchAdmission";
constexpr auto launchReady = L"Global\\SoloTerm.Update.LaunchReady.";
constexpr auto graphicalConsole = L"Local\\SoloTerm.Launch.GraphicalConsole.";
constexpr auto delegatedConsole = L"Local\\SoloTerm.Launch.DelegatedConsole.";

HANDLE OpenRedundantConsole()
{
    DWORD clients[2]{};
    if (GetConsoleProcessList(clients, _countof(clients)) != 1 || clients[0] != GetCurrentProcessId()) { return nullptr; }
    // A PTY's controller need not be a console client. Only our delegation owner can offer its presentation.
    wchar_t name[128];
    swprintf_s(name, L"%ls%lu", delegatedConsole, GetCurrentProcessId());
    return OpenEventW(SYNCHRONIZE | EVENT_MODIFY_STATE, FALSE, name);
}

HANDLE OfferConsoleRelease(DWORD child)
{
    wchar_t name[128];
    swprintf_s(name, L"%ls%lu", graphicalConsole, child);
    HANDLE offer = CreateEventW(nullptr, TRUE, FALSE, name);
    if (offer && GetLastError() == ERROR_ALREADY_EXISTS) { CloseHandle(offer); return nullptr; }
    return offer;
}

HANDLE AdmitLaunch(bool informationOnly)
{
    HANDLE admission = CreateMutexW(nullptr, FALSE, launchAdmission);
    if (!admission) { return nullptr; }
    for (;;) {
        DWORD acquired = WaitForSingleObject(admission, 30000);
        if (acquired != WAIT_OBJECT_0 && acquired != WAIT_ABANDONED) { CloseHandle(admission); return nullptr; }
        HANDLE ready = nullptr;
        HANDLE owner = nullptr;
        HANDLE snapshot = informationOnly ? INVALID_HANDLE_VALUE : CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (!informationOnly && snapshot == INVALID_HANDLE_VALUE) {
            ReleaseMutex(admission); CloseHandle(admission); return nullptr;
        }
        if (snapshot != INVALID_HANDLE_VALUE) {
            PROCESSENTRY32W process{};
            process.dwSize = sizeof(process);
            if (Process32FirstW(snapshot, &process)) {
                do {
                    wchar_t name[128];
                    swprintf_s(name, L"%ls%lu", launchReady, process.th32ProcessID);
                    HANDLE candidate = OpenEventW(SYNCHRONIZE, FALSE, name);
                    if (!candidate) {
                        if (GetLastError() == ERROR_ACCESS_DENIED) {
                            CloseHandle(snapshot); ReleaseMutex(admission); CloseHandle(admission); return nullptr;
                        }
                        continue;
                    }
                    if (WaitForSingleObject(candidate, 0) == WAIT_TIMEOUT) {
                        ready = candidate;
                        owner = OpenProcess(SYNCHRONIZE, FALSE, process.th32ProcessID);
                        break;
                    }
                    CloseHandle(candidate);
                } while (Process32NextW(snapshot, &process));
            }
            CloseHandle(snapshot);
        }
        if (!ready) { return admission; }
        ReleaseMutex(admission);
        HANDLE waiting[]{ready, owner};
        DWORD result = WaitForMultipleObjects(owner ? 2 : 1, waiting, FALSE, 180000);
        CloseHandle(ready);
        if (owner) { CloseHandle(owner); }
        if (result != WAIT_OBJECT_0 && result != WAIT_OBJECT_0 + 1) { CloseHandle(admission); return nullptr; }
        // A retiring owner transfers its event before exit; rescan for its helper before reading the active release.
    }
}

fs::path ActiveRelease()
{
    wchar_t value[32768]{};
    DWORD size = sizeof(value);
    if (RegGetValueW(HKEY_LOCAL_MACHINE, L"SOFTWARE\\SoloUI\\SoloTerm", L"Installation",
                     RRF_RT_REG_MULTI_SZ | RRF_SUBKEY_WOW6464KEY, nullptr, value, &size) != ERROR_SUCCESS) {
        return {};
    }
    const fs::path directory(value);
    if (!directory.is_absolute() || GetFileAttributesW((directory / L".soloterm-release").c_str()) == INVALID_FILE_ATTRIBUTES) {
        return {};
    }
    return directory;
}

const wchar_t* Arguments()
{
    const wchar_t* cursor = GetCommandLineW();
    if (*cursor == L'"') {
        ++cursor;
        while (*cursor && *cursor != L'"') { ++cursor; }
        if (*cursor) { ++cursor; }
    } else {
        while (*cursor && *cursor != L' ' && *cursor != L'\t') { ++cursor; }
    }
    return cursor;
}

int Launch(bool console, bool informationOnly)
{
    HANDLE admission = AdmitLaunch(informationOnly);
    if (!admission) {
        const auto message = L"SoloTerm is finishing an update. Try again after its installer finishes.";
        if (console) { fwprintf(stderr, L"%ls\n", message); }
        else { MessageBoxW(nullptr, message, L"SoloTerm", MB_OK | MB_ICONINFORMATION); }
        return 1;
    }
    auto release = ActiveRelease();
    if (release.empty()) {
        ReleaseMutex(admission); CloseHandle(admission);
        if (console) { fputws(L"SoloTerm has no active installed release.\n", stderr); }
        else { MessageBoxW(nullptr, L"SoloTerm has no active installed release.", L"SoloTerm", MB_OK | MB_ICONERROR); }
        return 1;
    }

    auto target = release / (console ? L"soloterm.exe" : L"SoloUI.Terminal.exe");
    std::wstring command = L"\"" + target.native() + L"\"" + Arguments();
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    GetStartupInfoW(&startup);
    startup.dwFlags &= STARTF_USESHOWWINDOW | STARTF_USESTDHANDLES;
    PROCESS_INFORMATION child{};
    HANDLE allocation = console ? OpenRedundantConsole() : nullptr;
    DWORD flags = CREATE_SUSPENDED;
    if (console && GetConsoleWindow() == nullptr) { flags |= CREATE_NO_WINDOW; }
    if (!CreateProcessW(target.c_str(), command.data(), nullptr, nullptr,
                        (startup.dwFlags & STARTF_USESTDHANDLES) != 0,
                        flags, nullptr, nullptr, &startup, &child)) {
        DWORD failure = GetLastError();
        if (allocation) { CloseHandle(allocation); }
        ReleaseMutex(admission); CloseHandle(admission);
        if (console) { fwprintf(stderr, L"SoloTerm could not start (Windows error %lu).\n", failure); }
        else { MessageBoxW(nullptr, L"The active SoloTerm release could not start.", L"SoloTerm", MB_OK | MB_ICONERROR); }
        return 1;
    }

    // Argument semantics belong to the release. Only its graphical path accepts this offer.
    HANDLE releaseConsole = allocation ? OfferConsoleRelease(child.dwProcessId) : nullptr;

    ReleaseMutex(admission);
    CloseHandle(admission);

    AllowSetForegroundWindow(child.dwProcessId);
    DWORD code = 1;
    if (ResumeThread(child.hThread) == static_cast<DWORD>(-1)) {
        TerminateProcess(child.hProcess, 1);
    } else if (!console) {
        code = 0;
    } else {
        for (;;) {
            HANDLE waiting[]{child.hProcess, releaseConsole};
            DWORD result = WaitForMultipleObjects(releaseConsole ? 2 : 1, waiting, FALSE, INFINITE);
            if (releaseConsole && (result == WAIT_OBJECT_0 + 1 ||
                result == WAIT_OBJECT_0 && WaitForSingleObject(releaseConsole, 0) == WAIT_OBJECT_0)) {
                // The release has already detached; retaining this alias must not retain an empty host.
                // Commit before detach can complete the console and retire a forwarded alias pane.
                if (SetEvent(allocation) && !FreeConsole()) { ResetEvent(allocation); }
                CloseHandle(releaseConsole);
                releaseConsole = nullptr;
            }
            if (result != WAIT_OBJECT_0 + 1) {
                if (result == WAIT_OBJECT_0) { GetExitCodeProcess(child.hProcess, &code); }
                break;
            }
        }
    }
    if (releaseConsole) { CloseHandle(releaseConsole); }
    if (allocation) { CloseHandle(allocation); }
    CloseHandle(child.hThread);
    CloseHandle(child.hProcess);
    return static_cast<int>(code);
}

HRESULT SaveShortcut(const wchar_t* path, const wchar_t* target)
{
    ComPtr<IShellLinkW> link;
    HRESULT result = CoCreateInstance(CLSID_ShellLink, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&link));
    if (FAILED(result)) { return result; }

    if (FAILED(result = link->SetPath(target)) ||
        FAILED(result = link->SetWorkingDirectory(L"%USERPROFILE%")) ||
        FAILED(result = link->SetIconLocation(target, 0)) ||
        FAILED(result = link->SetDescription(L"SoloTerm"))) {
        return result;
    }

    ComPtr<IPropertyStore> properties;
    result = link.As(&properties);
    if (FAILED(result)) { return result; }

    PROPVARIANT id{};
    result = InitPropVariantFromString(appId, &id);
    if (FAILED(result)) { return result; }
    result = properties->SetValue(PKEY_AppUserModel_ID, id);
    PropVariantClear(&id);
    if (FAILED(result = SUCCEEDED(result) ? properties->Commit() : result)) { return result; }

    ComPtr<IPersistFile> file;
    result = link.As(&file);
    return FAILED(result) ? result : file->Save(path, TRUE);
}
}

int wmain(int argc, wchar_t* argv[])
{
    if (argc == 4 && wcscmp(argv[1], L"--write-install-shortcut") == 0) {
        HRESULT result = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
        if (FAILED(result)) { return 1; }
        result = SaveShortcut(argv[2], argv[3]);
        CoUninitialize();
        if (FAILED(result)) { fwprintf(stderr, L"Could not create the SoloTerm shortcut (0x%08lx).\n", static_cast<unsigned long>(result)); }
        return FAILED(result) ? 1 : 0;
    }

    wchar_t binary[32768];
    const auto length = GetModuleFileNameW(nullptr, binary, _countof(binary));
    if (length == 0 || length >= _countof(binary)) { return 1; }
    return Launch(_wcsicmp(fs::path(binary).filename().c_str(), L"soloterm.exe") == 0,
        argc == 2 && wcscmp(argv[1], L"--version") == 0);
}
