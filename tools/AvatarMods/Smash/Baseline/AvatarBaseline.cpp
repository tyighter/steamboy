#include "hook.h"
#include "BuildTarget.h"
#include <algorithm>
#include <array>
#include <atomic>
#include <cstring>
#include <fstream>
#include <string>
#include <vector>

namespace {
using Id = std::array<unsigned char, 16>;
constexpr uint64_t BuildModelBuffer = 0x71002b36f0;
constexpr uint64_t ReadDescriptor = 0x71002c2960;
constexpr uint64_t UploadGeometry = 0x71002c2a40;
constexpr uint64_t DecompressZlib = 0x71039c1990;
constexpr uint64_t BuildBodyKey = 0x71017e99c0;
constexpr uint64_t MiiResourcePath = 0x71017dfe10;
const HookApi* api;
HookOrig build_buffer, get_descriptor, upload_geometry, decompress;
HookOrig build_body_key, build_resource_path;
HookOrig read_fighter, write_fighter;
HookOrig upload_fighter_portrait;
HookOrig draw_picker_tile, read_picker_name, bind_picker_picture;
thread_local bool player_head;
thread_local Id body_identity;
thread_local bool is_mii_body;
thread_local uint64_t shape_desc, shape_destination;
std::atomic<int> reports{6};

struct ModelRoute {
    Id id;
    std::string stock, avatar;
};
std::vector<ModelRoute> routes;
std::vector<Id> identities;
constexpr size_t PickerTextureBytes = 256 * 256 * 4 + 0xb0;
struct PickerPortrait {
    Id id;
    std::vector<uint8_t> image;
    uint64_t texture{};
};
std::vector<PickerPortrait> picker_portraits;
thread_local PickerPortrait* picker_profile;

int hex_digit(char c) {
    if (c >= '0' && c <= '9') return c - '0';
    if (c >= 'a' && c <= 'f') return c - 'a' + 10;
    return -1;
}

void read_routes() {
    std::ifstream file("config/steamboy-mii-models.txt");
    std::string identity;
    ModelRoute route;
    while (file >> identity >> route.stock >> route.avatar) {
        if (identity.size() != 32 || route.stock.size() != route.avatar.size() || route.stock.size() >= 255)
            continue;
        bool valid = true;
        for (size_t index = 0; index < route.id.size(); ++index) {
            const int high = hex_digit(identity[index * 2]);
            const int low = hex_digit(identity[index * 2 + 1]);
            if (high < 0 || low < 0) {
                valid = false;
                break;
            }
            route.id[index] = static_cast<unsigned char>((high << 4) | low);
        }
        if (valid) {
            routes.push_back(route);
            if (std::find(identities.begin(), identities.end(), route.id) == identities.end()) {
                identities.push_back(route.id);
                const std::string path = "config/steamboy-mii-portraits/" + identity + ".nutexb";
                std::ifstream image(path, std::ios::binary | std::ios::ate);
                if (image && image.tellg() == PickerTextureBytes) {
                    PickerPortrait portrait{route.id, std::vector<uint8_t>(PickerTextureBytes)};
                    image.seekg(0);
                    if (image.read(reinterpret_cast<char*>(portrait.image.data()), portrait.image.size()))
                        picker_portraits.push_back(std::move(portrait));
                }
            }
        }
    }
}

template<class T>
bool read(uint64_t address, T& value) {
    SIZE_T n{};
    return ReadProcessMemory(GetCurrentProcess(), reinterpret_cast<void*>(address), &value, sizeof(value), &n)
        && n == sizeof(value);
}

bool avatar_identity(const Id& id) {
    return std::find(identities.begin(), identities.end(), id) != identities.end();
}

void picker_tile(Ctx* context, void*) {
    auto previous = picker_profile;
    picker_profile = nullptr;
    draw_picker_tile(context);
    picker_profile = previous;
}

void picker_name(Ctx* context, void*) {
    if (context->x[30] == 0x71019c021c) {
        Id id{};
        if (read(context->x[0], id)) {
            const auto match = std::find_if(picker_portraits.begin(), picker_portraits.end(),
                                            [&](const auto& portrait) { return portrait.id == id; });
            if (match != picker_portraits.end()) picker_profile = &*match;
        }
    }
    read_picker_name(context);
}

uint64_t prepare_picker_texture(Ctx* context, const PickerPortrait& portrait) {
    // Keep the texture's game-owned reference and backing bytes for this game session.
    // The card can be reused without rebuilding its texture when the picker is reopened.
    context->x[0] = 0x1000;
    context->x[1] = PickerTextureBytes + 16;
    api->call(context, 0x710392e290);
    const auto data = context->x[0];
    SIZE_T count{};
    if (!data || !WriteProcessMemory(GetCurrentProcess(), reinterpret_cast<void*>(data),
                                    portrait.image.data(), portrait.image.size(), &count) ||
        count != portrait.image.size()) return 0;
    const auto holder = data + PickerTextureBytes;
    std::memset(reinterpret_cast<void*>(holder), 0, 16);
    context->x[0] = holder;
    context->x[1] = data;
    context->x[2] = PickerTextureBytes;
    context->x[3] = 0;
    api->call(context, 0x710377c0d0);
    uint64_t object{}, state{};
    if (!read(holder, object) || !read(object + 8, state) || !state) return 0;
    return state + 0x188;
}

void picker_picture(Ctx* context, void*) {
    uint64_t handle{}, pane{};
    if (context->x[30] != 0x71019c029c || !picker_profile ||
        !read(context->x[0] + 8, handle) || !read(handle + 8, pane) || !pane) {
        bind_picker_picture(context);
        return;
    }

    uint64_t registers[32];
    decltype(Ctx::v) vectors;
    std::memcpy(registers, context->x, sizeof(registers));
    std::memcpy(vectors, context->v, sizeof(vectors));
    auto& portrait = *picker_profile;
    if (!portrait.texture) portrait.texture = prepare_picker_texture(context, portrait);
    if (portrait.texture) {
        context->x[0] = pane;
        context->x[1] = portrait.texture;
        context->x[2] = 0;
        api->call(context, 0x710379e9c0);
    }
    std::memcpy(context->x, registers, sizeof(registers));
    std::memcpy(context->v, vectors, sizeof(vectors));
    if (!portrait.texture) bind_picker_picture(context);
}

constexpr uint64_t FighterRecordSize = 0x64340;
constexpr uint64_t PortraitOffset = 0x1b0;
constexpr uint32_t PortraitSize = 320 * 320 * 4;
constexpr uint32_t PortraitTextureLength = PortraitSize + 0xb0;

void repair_fighter_portrait(uint64_t record) {
    Id id{};
    uint32_t version{}, size{};
    if (!read(record + 4, version) || version != 5 ||
        !read(record + 0x148, id) || !avatar_identity(id) ||
        !read(record + 0x1ac, size) || size != PortraitTextureLength) return;

    const auto image = record + PortraitOffset;
    std::vector<uint8_t> pixels(PortraitSize);
    SIZE_T copied{};
    if (!ReadProcessMemory(GetCurrentProcess(), reinterpret_cast<const void*>(image),
                           pixels.data(), pixels.size(), &copied) || copied != pixels.size()) return;
    // The capture's mask can omit the custom meshes while retaining stock equipment.
    // Only repair a substantial loss of alpha and preserve every pixel covered by the native mask.
    size_t colored = 0, missing = 0;
    for (size_t p = 0; p < pixels.size(); p += 4) {
        if ((std::max)({pixels[p], pixels[p + 1], pixels[p + 2]}) > 8) {
            ++colored;
            if (!pixels[p + 3]) ++missing;
        }
    }
    if (missing < 128 || missing * 5 < colored) return;
    for (size_t p = 0; p < pixels.size(); p += 4) {
        if (!pixels[p + 3] && (pixels[p] | pixels[p + 1] | pixels[p + 2])) pixels[p + 3] = 255;
    }
    if (WriteProcessMemory(GetCurrentProcess(), reinterpret_cast<void*>(image),
                           pixels.data(), pixels.size(), &copied) && copied == pixels.size())
        api->log("[SteamBoy Mii] Restored an avatar fighter portrait");
}

void load_portrait(Ctx* context, void*) {
    const auto record = context->x[2];
    const bool fighter = context->x[30] == 0x71037c6f24 && context->x[1] == 0 &&
        context->x[3] == FighterRecordSize;
    read_fighter(context);
    if (fighter && context->x[0] == 0) repair_fighter_portrait(record);
}

void save_portrait(Ctx* context, void*) {
    if (context->x[30] == 0x710372309c && context->x[1] == 0 && context->x[3] == FighterRecordSize)
        repair_fighter_portrait(context->x[2]);
    write_fighter(context);
}

void show_portrait(Ctx* context, void*) {
    if (context->x[1] >= PortraitOffset && context->x[2] == PortraitTextureLength)
        repair_fighter_portrait(context->x[1] - PortraitOffset);
    upload_fighter_portrait(context);
}

void per_identity(Ctx* context, void*) {
    uint64_t record{};
    Id id{};
    const bool previous = player_head;
    player_head = read(context->x[31] + 40, record) && read(record, id) && avatar_identity(id);
    build_buffer(context);
    player_head = previous;
}

void find_shape(Ctx* context, void*) {
    const auto caller = context->x[30];
    get_descriptor(context);
    if (player_head && caller == 0x71002b7674) shape_desc = context->x[0];
}

void trace_upload(Ctx* context, void*) {
    const auto previous = shape_destination;
    if (player_head) shape_destination = context->x[1];
    upload_geometry(context);
    shape_destination = previous;
}

void mask_native_shape(Ctx* context, void*) {
    const auto dst = context->x[0];
    const auto buffer_size = context->x[1];
    decompress(context);
    if (!player_head || !shape_destination || dst != shape_destination || !context->x[0]) return;
    std::array<uint32_t, 16> descriptor{};
    if (!read(shape_desc, descriptor)) return;
    const uint64_t index_offset = descriptor[14];
    const uint64_t index_size = descriptor[15];
    if (index_offset + index_size > buffer_size || index_size % 2) return;
    std::memset(reinterpret_cast<void*>(dst + index_offset), 0, index_size);
    if (reports.fetch_sub(1) > 0) api->log("[SteamBoy Mii] Substituted the SteamBoy avatar head");
}

void per_body(Ctx* context, void*) {
    const Id previous_id = body_identity;
    const bool previous_flag = is_mii_body;
    is_mii_body = context->x[2] >= 0x48 && context->x[2] <= 0x4a &&
        read(context->x[0] + 0x28, body_identity);
    build_body_key(context);
    body_identity = previous_id;
    is_mii_body = previous_flag;
}

void route_body_path(Ctx* context, void*) {
    const auto output = context->x[0];
    const bool body_model = is_mii_body && context->x[2] == 0x13 && context->x[30] == 0x71017e9b28;
    build_resource_path(context);
    std::array<char, 256> path{};
    if (!body_model || !read(output, path)) return;
    path.back() = 0;
    for (const auto& route : routes) {
        if (body_identity == route.id && route.stock == path.data()) {
            std::memcpy(reinterpret_cast<void*>(output), route.avatar.c_str(), route.avatar.size() + 1);
            api->log("[SteamBoy Mii] Selected an avatar fighter model");
            return;
        }
    }
}
}

extern "C" MOD_EXPORT void mod_init(const HookApi* hooks) {
    api = hooks;
    if (!supported_open_smash()) return;
    read_routes();
    if (routes.empty()) return;
    if (!picker_portraits.empty()) {
        api->install(0x71019c0120, picker_tile, nullptr, &draw_picker_tile);
        api->install(0x71037575a0, picker_name, nullptr, &read_picker_name);
        api->install(0x7103779570, picker_picture, nullptr, &bind_picker_picture);
    }
    api->install_name("_ZN2nn2fs8ReadFileENS0_10FileHandleElPvm", load_portrait, nullptr, &read_fighter);
    api->install_name("_ZN2nn2fs9WriteFileENS0_10FileHandleElPKvmRKNS0_11WriteOptionE", save_portrait,
                      nullptr, &write_fighter);
    api->install(0x710377c0d0, show_portrait, nullptr, &upload_fighter_portrait);
    api->install(BuildBodyKey, per_body, nullptr, &build_body_key);
    api->install(MiiResourcePath, route_body_path, nullptr, &build_resource_path);
    if (api->install(BuildModelBuffer, per_identity, nullptr, &build_buffer) &&
        api->install(ReadDescriptor, find_shape, nullptr, &get_descriptor) &&
        api->install(UploadGeometry, trace_upload, nullptr, &upload_geometry) &&
        api->install(DecompressZlib, mask_native_shape, nullptr, &decompress)) {
        api->log("[SteamBoy Mii] Avatar fighter mod active");
    }
}
