#include "hook.h"
#include "BuildTarget.h"
#include <array>
#include <algorithm>
#include <cstring>
#include <fstream>
#include <vector>

namespace {
constexpr uint64_t HatList = 0x7103275200;
constexpr uint64_t IsUnlocked = 0x71017979d0;
constexpr uint64_t FormatResource = 0x710147f330;
constexpr uint64_t HashMask = 0xffffffffff;
constexpr uint64_t ValidHashTag = 0x5a00000000000000;
const HookApi* api;
HookOrig original_list, original_unlocked, original_resource;
std::vector<uint64_t> custom_hats;

bool is_custom(uint64_t id) {
    return (id & 0xff00000000000000) == ValidHashTag &&
        std::find(custom_hats.begin(), custom_hats.end(), id & HashMask) != custom_hats.end();
}

void unlocked(Ctx* context, void*) {
    if (is_custom(context->x[0])) {
        context->x[0] = 1;
        api->log("[headgear-test] Recognized an exported avatar hat");
        return;
    }
    original_unlocked(context);
}

void prioritize(Ctx* context, void*) {
    const auto pointer = context->x[0];
    original_list(context);
    std::array<uint64_t, 3> range{};
    SIZE_T count{};
    if (!ReadProcessMemory(GetCurrentProcess(), reinterpret_cast<void*>(pointer),
                           range.data(), sizeof(range), &count) || count != sizeof(range)) return;
    if (!range[0] || range[1] < range[0] || range[2] < range[1] ||
        (range[1] - range[0]) % 8 || (range[1] - range[0]) / 8 > 256) return;
    std::vector<uint64_t> hats(static_cast<size_t>((range[1] - range[0]) / 8));
    if (hats.empty() || !ReadProcessMemory(GetCurrentProcess(), reinterpret_cast<void*>(range[0]),
                                          hats.data(), hats.size() * 8, &count) || count != hats.size() * 8) return;
    auto boundary = std::stable_partition(hats.begin(), hats.end(), is_custom);
    if (boundary == hats.begin()) return;
    if (WriteProcessMemory(GetCurrentProcess(), reinterpret_cast<void*>(range[0]),
                           hats.data(), hats.size() * 8, &count) && count == hats.size() * 8)
        api->log("[headgear-test] Moved exported avatar hats to the top of the list");
}

void preload(Ctx* context, void*) {
    const auto output = context->x[0];
    const auto caller = context->x[30];
    original_resource(context);
    if (caller != 0x71017e6dc0 && caller != 0x71017dfd78) return;
    constexpr char avatar_group[] = "miihat/sbhat_";
    constexpr char preload_group[] = "miihat/lady";
    std::array<char, sizeof(avatar_group) - 1> current{};
    SIZE_T count{};
    if (ReadProcessMemory(GetCurrentProcess(), reinterpret_cast<void*>(output),
                          current.data(), current.size(), &count) && count == current.size() &&
        std::memcmp(current.data(), avatar_group, current.size()) == 0) {
        constexpr uint16_t length = sizeof(preload_group) - 1;
        std::memcpy(reinterpret_cast<void*>(output), preload_group, sizeof(preload_group));
        std::memcpy(reinterpret_cast<void*>(output + 0x100), &length, sizeof(length));
        api->log("[headgear-test] Preloaded custom hat resources from their archive group");
    }
}
}

extern "C" MOD_EXPORT void mod_init(const HookApi* hooks) {
    api = hooks;
    if (!supported_open_smash()) return;
    std::ifstream file("config/steamboy-headgear.txt");
    uint64_t id{};
    while ((file >> std::hex >> id) && id && id <= HashMask) custom_hats.push_back(id);
    if (custom_hats.empty()) return;
    api->install(IsUnlocked, unlocked, nullptr, &original_unlocked);
    api->install(HatList, prioritize, nullptr, &original_list);
    api->install(FormatResource, preload, nullptr, &original_resource);
}
