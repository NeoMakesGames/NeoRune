#define WIN32_LEAN_AND_MEAN
#define UNICODE
#define _UNICODE
#include <windows.h>
#include <wchar.h>
#include "world_host.h"

// Native Loader loads ~mods/<folder>/<folder>.dll with LoadLibraryExW.
// Work runs after DllMain returns; never wait for a child while holding the loader lock.
static HMODULE module;
static HANDLE lifetime_job;
static volatile LONG state;
static volatile LONG error_code;

__declspec(dllexport) DWORD __cdecl NeoCatState(void) {
    return (DWORD)InterlockedCompareExchange(&state, 0, 0);
}
__declspec(dllexport) DWORD __cdecl NeoCatError(void) {
    return (DWORD)InterlockedCompareExchange(&error_code, 0, 0);
}

static DWORD fail(DWORD error) {
    InterlockedExchange(&error_code, (LONG)error);
    InterlockedExchange(&state, 2);
    OutputDebugStringW(L"NeoCat: native transport startup failed.\n");
    return error;
}

static DWORD WINAPI start_transport(LPVOID unused) {
    (void)unused;
    // Keep the code mapped until the host process exits, including a failed startup.
    HMODULE pinned;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_PIN,
                           (LPCWSTR)(const void *)&start_transport, &pinned)) return fail(GetLastError());
    InterlockedExchange(&state, 1);
    NeoCatRegisterWorldHost();
    wchar_t *directory = HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, 32768 * sizeof(wchar_t));
    wchar_t *exe = HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, 32768 * sizeof(wchar_t));
    wchar_t *command = HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, 32768 * sizeof(wchar_t));
    DWORD error = ERROR_NOT_ENOUGH_MEMORY;
    if (!directory || !exe || !command) goto cleanup;
    DWORD count = GetModuleFileNameW(module, directory, 32768);
    if (!count || count >= 32768) { error = ERROR_FILENAME_EXCED_RANGE; goto cleanup; }
    wchar_t *slash = wcsrchr(directory, L'\\');
    if (!slash) { error = ERROR_PATH_NOT_FOUND; goto cleanup; }
    slash[1] = L'\0';
    const wchar_t suffix[] = L"NeoRune.Multiplayer.exe";
    size_t length = wcslen(directory);
    if (length + wcslen(suffix) + 4 >= 32768) { error = ERROR_FILENAME_EXCED_RANGE; goto cleanup; }
    memcpy(exe, directory, length * sizeof(wchar_t));
    memcpy(exe + length, suffix, sizeof(suffix));
    DWORD attributes = GetFileAttributesW(exe);
    if (attributes == INVALID_FILE_ATTRIBUTES || (attributes & FILE_ATTRIBUTE_DIRECTORY)) { error = ERROR_FILE_NOT_FOUND; goto cleanup; }
    command[0] = L'"';
    memcpy(command + 1, exe, wcslen(exe) * sizeof(wchar_t));
    command[wcslen(exe) + 1] = L'"';

    HANDLE job = CreateJobObjectW(NULL, NULL);
    if (!job) { error = GetLastError(); goto cleanup; }
    JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits = {0};
    limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
    if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, &limits, sizeof(limits))) {
        error = GetLastError(); CloseHandle(job); goto cleanup;
    }
    // Publish the handle before creating anything, so host exit always closes this job.
    InterlockedExchangePointer(&lifetime_job, job);
    STARTUPINFOW startup = {0};
    startup.cb = sizeof(startup);
    startup.dwFlags = STARTF_USESHOWWINDOW;
    startup.wShowWindow = SW_HIDE;
    PROCESS_INFORMATION process = {0};
    if (!CreateProcessW(exe, command, NULL, NULL, FALSE, CREATE_NO_WINDOW | CREATE_SUSPENDED,
                        NULL, directory, &startup, &process)) { error = GetLastError(); goto cleanup; }
    // A suspended child cannot run outside our lifetime job if assignment fails.
    if (!AssignProcessToJobObject(job, process.hProcess)) {
        error = GetLastError(); TerminateProcess(process.hProcess, error);
        CloseHandle(process.hThread); CloseHandle(process.hProcess); goto cleanup;
    }
    if (ResumeThread(process.hThread) == (DWORD)-1) {
        error = GetLastError(); TerminateProcess(process.hProcess, error);
        CloseHandle(process.hThread); CloseHandle(process.hProcess); goto cleanup;
    }
    CloseHandle(process.hThread);
    // This worker belongs to the loaded mod, not to a Windows startup/background game watcher.
    // Waiting here records early startup failure and keeps diagnostics truthful.
    InterlockedExchange(&state, 3);
    WaitForSingleObject(process.hProcess, INFINITE);
    GetExitCodeProcess(process.hProcess, &error);
    CloseHandle(process.hProcess);
    if (error == 0) error = ERROR_PROCESS_ABORTED;

cleanup:
    if (directory) HeapFree(GetProcessHeap(), 0, directory);
    if (exe) HeapFree(GetProcessHeap(), 0, exe);
    if (command) HeapFree(GetProcessHeap(), 0, command);
    HANDLE job_to_close = InterlockedExchangePointer(&lifetime_job, NULL);
    if (job_to_close) CloseHandle(job_to_close);
    return fail(error);
}

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID reserved) {
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH) {
        module = instance;
        DisableThreadLibraryCalls(instance);
        HANDLE thread = CreateThread(NULL, 0, start_transport, NULL, 0, NULL);
        if (thread) CloseHandle(thread);
        else { InterlockedExchange(&error_code, (LONG)GetLastError()); InterlockedExchange(&state, 2); }
    } else if (reason == DLL_PROCESS_DETACH) {
        HANDLE job = InterlockedExchangePointer(&lifetime_job, NULL);
        if (job) CloseHandle(job);
    }
    return TRUE;
}
