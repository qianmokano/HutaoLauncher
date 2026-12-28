// 端到端测试用的假游戏：复刻 UnlockerStub 依赖的内存布局和窗口类。
// 以 BetterGI.exe 为名运行时，只记录收到的命令行参数。
#include <Windows.h>
#include <cstdint>
#include <cstring>
#include <fstream>
#include <string>

#pragma section("il2cpp", read, execute)
__declspec(allocate("il2cpp")) extern const uint8_t Code[64] = { 0xCC };
volatile int32_t Framerate = 60;

static void WriteRel32(uint8_t* at, const void* target)
{
    const auto rel = static_cast<int32_t>(static_cast<const uint8_t*>(target) - (at + 4));
    std::memcpy(at, &rel, 4);
}

static void WriteCode(bool compatible)
{
    auto code = const_cast<uint8_t*>(Code);
    DWORD old;
    VirtualProtect(code, sizeof(Code), PAGE_EXECUTE_READWRITE, &old);
    std::memset(code, 0xCC, sizeof(Code));
    if (compatible) {
        const uint8_t call[] = { 0xB9, 0x3C, 0, 0, 0, 0xE8 };   // mov ecx, 60; call thunk
        std::memcpy(code, call, sizeof(call));
        WriteRel32(code + 6, code + 32);
        code[32] = 0xE9;                                        // thunk: jmp setter
        WriteRel32(code + 33, code + 48);
        code[48] = 0x89; code[49] = 0x0D;                       // setter: mov [Framerate], ecx; ret
        WriteRel32(code + 50, const_cast<int32_t*>(&Framerate));
        code[54] = 0xC3;
    }
    VirtualProtect(code, sizeof(Code), old, &old);
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR args, int)
{
    wchar_t path[MAX_PATH];
    GetModuleFileNameW(nullptr, path, MAX_PATH);
    std::wstring exe(path), dir = exe.substr(0, exe.find_last_of(L'\\') + 1);

    char narrow[512]{};
    WideCharToMultiByte(CP_UTF8, 0, args, -1, narrow, sizeof(narrow), nullptr, nullptr);
    if (exe.ends_with(L"BetterGI.exe")) {
        std::ofstream(dir + L"bettergi-args.txt") << narrow;
        return 0;
    }
    std::ofstream(dir + L"game-args.txt") << narrow;

    WriteCode(std::strstr(narrow, "--incompatible") == nullptr);

    WNDCLASSW wc{};
    wc.lpfnWndProc = DefWindowProcW;
    wc.hInstance = instance;
    wc.lpszClassName = L"UnityWndClass";
    RegisterClassW(&wc);
    CreateWindowExW(0, wc.lpszClassName, L"FakeGame", WS_OVERLAPPEDWINDOW | WS_VISIBLE, 0, 0, 320, 180, nullptr, nullptr, instance, nullptr);
    SetTimer(nullptr, 0, 100, nullptr);

    // 有 stop.txt 或超过 60 秒就退出
    const auto start = GetTickCount64();
    MSG msg;
    while (GetMessageW(&msg, nullptr, 0, 0) > 0) {
        if (msg.message == WM_TIMER) {
            std::ofstream(dir + L"framerate.txt") << Framerate;
            if (GetFileAttributesW((dir + L"stop.txt").c_str()) != INVALID_FILE_ATTRIBUTES || GetTickCount64() - start > 60000)
                return 0;
        }
        DispatchMessageW(&msg);
    }
    return 0;
}
