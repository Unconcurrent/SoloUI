#define WIN32_LEAN_AND_MEAN
#define NETHOST_USE_AS_STATIC
#include <Windows.h>
#include <ShlObj.h>
#include <cstdio>
#include <filesystem>
#include <memory>
#include <vector>
#include "hostfxr.h"
#include "nethost.h"

namespace {
namespace fs = std::filesystem;

fs::path RegisteredRoot()
{
    wchar_t value[32768];
    DWORD bytes = sizeof(value);
    constexpr auto key = L"SOFTWARE\\dotnet\\Setup\\InstalledVersions\\x64";
    if (RegGetValueW(HKEY_LOCAL_MACHINE, key, L"InstallLocation", RRF_RT_REG_SZ | RRF_SUBKEY_WOW6464KEY,
                     nullptr, value, &bytes) != ERROR_SUCCESS) {
        return {};
    }
    return value;
}

fs::path ProgramFilesRoot()
{
    PWSTR directory = nullptr;
    if (FAILED(SHGetKnownFolderPath(FOLDERID_ProgramFiles, KF_FLAG_DONT_VERIFY, nullptr, &directory))) {
        return {};
    }
    const std::unique_ptr<wchar_t, decltype(&CoTaskMemFree)> owned(directory, &CoTaskMemFree);
    return fs::path(owned.get()) / L"dotnet";
}

fs::path ResolveHost(const fs::path& root)
{
    if (!root.is_absolute()) { return {}; }
    const get_hostfxr_parameters options{ sizeof(options), nullptr, root.c_str() };
    wchar_t path[32768];
    size_t length = _countof(path);
    return get_hostfxr_path(path, &length, &options) == 0 ? fs::path(path) : fs::path{};
}

int Run(int argc, wchar_t* argv[])
{
    wchar_t executable[32768];
    const auto length = GetModuleFileNameW(nullptr, executable, _countof(executable));
    if (length == 0 || length >= _countof(executable)) { return 1; }
    const auto app = fs::path(executable).parent_path() / L"SoloUI.Terminal.dll";
    auto root = RegisteredRoot();
    auto hostfxr = ResolveHost(root);
    if (hostfxr.empty()) {
        root = ProgramFilesRoot();
        hostfxr = ResolveHost(root);
    }
    if (hostfxr.empty()) {
        fputws(L"SoloTerm requires a compatible machine-wide x64 .NET runtime.\n", stderr);
        return 1;
    }

    auto library = LoadLibraryExW(hostfxr.c_str(), nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
    if (!library) { return 1; }
    const auto initialize = reinterpret_cast<hostfxr_initialize_for_dotnet_command_line_fn>(
        GetProcAddress(library, "hostfxr_initialize_for_dotnet_command_line"));
    const auto run = reinterpret_cast<hostfxr_run_app_fn>(GetProcAddress(library, "hostfxr_run_app"));
    const auto close = reinterpret_cast<hostfxr_close_fn>(GetProcAddress(library, "hostfxr_close"));
    if (!initialize || !run || !close) { return 1; }

    // The host option wins over ambient policy and is removed before passing argv to SoloTerm.
    std::vector<const wchar_t*> arguments{ L"--roll-forward", L"LatestMajor", app.c_str() };
    arguments.insert(arguments.end(), argv + 1, argv + argc);
    const hostfxr_initialize_parameters options{ sizeof(options), executable, root.c_str() };
    hostfxr_handle context = nullptr;
    const auto status = initialize(static_cast<int>(arguments.size()), arguments.data(), &options, &context);
    if (status < 0) { return status; }
    const auto result = run(context);
    close(context);
    return result;
}
}

int wmain(int argc, wchar_t* argv[])
{
    return Run(argc, argv);
}
