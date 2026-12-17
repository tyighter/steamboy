#pragma once

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <bcrypt.h>
#include <array>
#include <vector>

#pragma comment(lib, "bcrypt.lib")

inline bool supported_open_smash() {
    constexpr char digest_string[] = "cb80443f48ded42631fa036ae4da572661121eb2f2c345858e842b0510e5cdbb";
    constexpr char digits[] = "0123456789abcdef";
    std::array<wchar_t, 32768> executable{};
    const DWORD length = GetModuleFileNameW(nullptr, executable.data(), static_cast<DWORD>(executable.size()));
    if (!length || length >= executable.size()) return false;
    const auto file = CreateFileW(executable.data(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING,
                                  FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
    if (file == INVALID_HANDLE_VALUE) return false;
    BCRYPT_ALG_HANDLE algorithm{};
    BCRYPT_HASH_HANDLE hash{};
    std::array<unsigned char, 32> digest{};
    std::vector<unsigned char> buffer(1024 * 1024);
    bool ok = BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, nullptr, 0) == 0 &&
              BCryptCreateHash(algorithm, &hash, nullptr, 0, nullptr, 0, 0) == 0;
    while (ok) {
        DWORD bytes{};
        ok = ReadFile(file, buffer.data(), static_cast<DWORD>(buffer.size()), &bytes, nullptr);
        if (!ok || !bytes) break;
        ok = BCryptHashData(hash, buffer.data(), bytes, 0) == 0;
    }
    if (ok) ok = BCryptFinishHash(hash, digest.data(), static_cast<ULONG>(digest.size()), 0) == 0;
    if (hash) BCryptDestroyHash(hash);
    if (algorithm) BCryptCloseAlgorithmProvider(algorithm, 0);
    CloseHandle(file);
    if (!ok) return false;
    for (size_t i = 0; i < digest.size(); ++i) {
        if (digest_string[i * 2] != digits[digest[i] >> 4] ||
            digest_string[i * 2 + 1] != digits[digest[i] & 15]) return false;
    }
    return true;
}
