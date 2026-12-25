#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <stdlib.h>
#include <wchar.h>
#include "world_host.h"

// No build-specific addresses. Everything is found in the running game, so a game
// update does not need a new calibration:
//  - FNamePool and GUObjectArray are located by scanning the executable's .data
//    section (the same heuristic NeoRune.Discovery uses) and validated against the
//    first object's name ("/Script/CoreUObject").
//  - Field offsets (World.NetDriver, Pawn.PlayerState, ...) are read from the
//    game's own reflection data by property name.
//  - UGameInstance::EnableListenServer is not reflected. It is the only virtual of
//    the live game instance whose code references the L"Listen" URL option; if
//    zero or several slots match, hosting is refused instead of guessing a call.
// Only UE 5.6 engine-level layout constants remain below. No engine code is
// patched, and no authority bits are written.
#define OBJ_FLAGS 0x08
#define OBJ_CLASS 0x10
#define OBJ_NAME 0x18
#define OBJ_OUTER 0x20
#define STRUCT_SUPER 0x40
#define STRUCT_CHILD_PROPERTIES 0x50
#define STRUCT_SIZE 0x58
#define FFIELD_NEXT 0x18
#define FFIELD_NAME 0x20
#define PROPERTY_OFFSET 0x48
#define MAX_VTABLE_SLOTS 320
#define MAX_FUNCTION_SCAN 0x600

typedef const char *(__cdecl *BridgeFn)(const char *);
typedef int (__cdecl *RegisterFn)(const char *, const char *, BridgeFn);
typedef unsigned char (*EnableListenFn)(void *, unsigned char, int);
static uintptr_t image, image_hi, data_lo, data_hi, rdata_lo, rdata_hi;
static uintptr_t name_blocks, object_array;
static int globals_state; // 0 unknown, 1 found, -1 not found (retried on a later call)
static DWORD game_thread;
static uintptr_t cached_driver;
static uintptr_t hosted_instance;
static uintptr_t listen_vtable, listen_entry;
static __thread char reply[512];

static int readable(uintptr_t p, size_t n) {
    MEMORY_BASIC_INFORMATION m;
    if (!p || n > SIZE_MAX - p || !VirtualQuery((void *)p, &m, sizeof(m))) return 0;
    DWORD prot = m.Protect & 0xff;
    return m.State == MEM_COMMIT && !(m.Protect & PAGE_GUARD) &&
        prot != PAGE_NOACCESS && prot != 0 && p + n <= (uintptr_t)m.BaseAddress + m.RegionSize;
}
static uintptr_t ptr(uintptr_t p) { uintptr_t v = 0; if (readable(p, sizeof(v))) memcpy(&v, (void *)p, sizeof(v)); return v; }
static uint32_t u32(uintptr_t p) { uint32_t v = 0; if (readable(p, 4)) memcpy(&v, (void *)p, 4); return v; }
static int32_t i32(uintptr_t p) { return (int32_t)u32(p); }

static int sections(void) {
    if (image_hi) return 1;
    image = (uintptr_t)GetModuleHandleW(NULL);
    if (!readable(image, 0x1000)) return 0;
    IMAGE_DOS_HEADER *dos = (IMAGE_DOS_HEADER *)image;
    if (dos->e_magic != IMAGE_DOS_SIGNATURE || dos->e_lfanew < 0 || dos->e_lfanew > 0x800) return 0;
    IMAGE_NT_HEADERS64 *nt = (IMAGE_NT_HEADERS64 *)(image + dos->e_lfanew);
    if (nt->Signature != IMAGE_NT_SIGNATURE || nt->FileHeader.Machine != IMAGE_FILE_MACHINE_AMD64) return 0;
    IMAGE_SECTION_HEADER *s = IMAGE_FIRST_SECTION(nt);
    for (int i = 0; i < nt->FileHeader.NumberOfSections && i < 96; i++, s++) {
        uintptr_t lo = image + s->VirtualAddress, hi = lo + s->Misc.VirtualSize;
        if (!memcmp(s->Name, ".data", 6)) { data_lo = lo; data_hi = hi; }
        else if (!memcmp(s->Name, ".rdata", 7)) { rdata_lo = lo; rdata_hi = hi; }
    }
    image_hi = image + nt->OptionalHeader.SizeOfImage;
    // Protected executables can rename sections; fall back to the whole image.
    if (!data_lo) { data_lo = image; data_hi = image_hi; }
    if (!rdata_lo) { rdata_lo = image; rdata_hi = image_hi; }
    return 1;
}
// Code of the game executable itself (protected builds may keep it outside ".text").
static size_t executable(uintptr_t p) {
    MEMORY_BASIC_INFORMATION m;
    if (p < image || p >= image_hi || !VirtualQuery((void *)p, &m, sizeof(m)) || m.State != MEM_COMMIT || (m.Protect & PAGE_GUARD)) return 0;
    if (!(m.Protect & (PAGE_EXECUTE_READ | PAGE_EXECUTE_READWRITE | PAGE_EXECUTE_WRITECOPY))) return 0;
    return (uintptr_t)m.BaseAddress + m.RegionSize - p;
}
static int name_at_with(uintptr_t blocks, uintptr_t fname, char *out, size_t capacity) {
    uint32_t id = u32(fname), number = u32(fname + 4);
    uintptr_t block = ptr(blocks + (uintptr_t)(id >> 16) * 8);
    uintptr_t entry = block + (uintptr_t)(id & 65535) * 2;
    uint16_t header = 0;
    if (!block || !readable(entry, 2)) return 0;
    memcpy(&header, (void *)entry, 2);
    size_t length = header >> 6;
    if (!length || length > 120 || length + 16 >= capacity || !readable(entry + 2, length * ((header & 1) ? 2 : 1))) return 0;
    for (size_t i = 0; i < length; i++) out[i] = (char)*(unsigned char *)(entry + 2 + i * ((header & 1) ? 2 : 1));
    out[length] = 0;
    if (number) snprintf(out + length, capacity - length, "_%u", number - 1);
    return 1;
}
static int name_at(uintptr_t fname, char *out, size_t capacity) { return name_at_with(name_blocks, fname, out, capacity); }
static int name(uintptr_t object, char *out, size_t capacity) { return name_at(object + OBJ_NAME, out, capacity); }
static uintptr_t object_at_with(uintptr_t array, uint32_t index) {
    uintptr_t chunk = ptr(ptr(array + 0x10) + (uintptr_t)(index / 65536) * 8);
    return chunk ? ptr(chunk + (uintptr_t)(index % 65536) * 24) : 0;
}
static int plausible_pointer(uintptr_t v) { return v >= 0x10000 && v <= 0x7fffffffffffULL; }
// FNamePool: Blocks[0] follows CurrentBlock/CurrentByteCursor and starts with the "None" entry.
static int name_pool_candidate(uintptr_t at) {
    uintptr_t v = ptr(at);
    uint32_t block = u32(at - 8), cursor = u32(at - 4);
    char head[8];
    if (!plausible_pointer(v) || block == 0 || block >= 4096 || cursor >= 0x40000 || !readable(v, 8)) return 0;
    memcpy(head, (void *)v, 8);
    return !memcmp(head + 2, "None", 4);
}
// FUObjectArray: ObjObjects (FChunkedFixedUObjectArray) sits at +0x10.
static int object_array_candidate(uintptr_t at) {
    uintptr_t v = ptr(at);
    int32_t max = i32(at + 16), count = i32(at + 20), max_chunks = i32(at + 24), chunks = i32(at + 28);
    if (!plausible_pointer(v) || max <= 100000 || max >= 10000000 || count <= 1000 || count > max) return 0;
    if (chunks != (count + 65535) / 65536 || chunks <= 0 || chunks > max_chunks) return 0;
    uintptr_t first = ptr(v);
    return first && readable(ptr(first), 8);
}
static int locate_globals(void) {
    if (globals_state == 1) return 1;
    if (!sections()) return 0;
    uintptr_t pools[8], arrays[8];
    int pool_count = 0, array_count = 0;
    for (uintptr_t page = data_lo & ~(uintptr_t)0xfff; page < data_hi && (pool_count < 8 || array_count < 8); page += 0x1000) {
        if (!readable(page, 0x1000)) continue;
        for (uintptr_t at = page; at < page + 0x1000; at += 8) {
            if (at < data_lo + 16 || at + 32 > data_hi) continue;
            // Cheap in-page filter first; the full checks query memory protection.
            int maybe_pool = 1, maybe_array = 1;
            if (at >= page + 8 && at + 32 <= page + 0x1000) {
                uint64_t v; uint32_t block, cursor; int32_t max, count, max_chunks, chunks;
                memcpy(&v, (void *)at, 8);
                if (!plausible_pointer((uintptr_t)v)) continue;
                memcpy(&block, (void *)(at - 8), 4); memcpy(&cursor, (void *)(at - 4), 4);
                memcpy(&max, (void *)(at + 16), 4); memcpy(&count, (void *)(at + 20), 4);
                memcpy(&max_chunks, (void *)(at + 24), 4); memcpy(&chunks, (void *)(at + 28), 4);
                maybe_pool = block > 0 && block < 4096 && cursor < 0x40000;
                maybe_array = max > 100000 && max < 10000000 && count > 1000 && count <= max &&
                    chunks == (count + 65535) / 65536 && chunks <= max_chunks;
            }
            if (maybe_pool && pool_count < 8 && name_pool_candidate(at)) pools[pool_count++] = at;
            if (maybe_array && array_count < 8 && object_array_candidate(at)) arrays[array_count++] = at - 0x10;
        }
    }
    // A false candidate cannot decode the first object's package name.
    for (int a = 0; a < array_count; a++)
        for (int p = 0; p < pool_count; p++) {
            char buffer[160];
            uintptr_t first = object_at_with(arrays[a], 0);
            if (first && name_at_with(pools[p], first + OBJ_NAME, buffer, sizeof(buffer)) && !strcmp(buffer, "/Script/CoreUObject")) {
                name_blocks = pools[p]; object_array = arrays[a]; globals_state = 1;
                return 1;
            }
        }
    globals_state = -1;
    return 0;
}
static int class_is(uintptr_t o, const char *expected) {
    uintptr_t cls = ptr(o + OBJ_CLASS);
    for (int depth = 0; cls && depth < 32; depth++, cls = ptr(cls + STRUCT_SUPER)) {
        char buffer[160];
        if (!name(cls, buffer, sizeof(buffer))) return 0;
        if (!strcmp(buffer, expected)) return 1;
    }
    return 0;
}
static int live(uintptr_t o) { return readable(o, 0x28) && !(u32(o + OBJ_FLAGS) & (0x10U | 0x20U | 0x8000U | 0x10000U)); }

// Offsets from the game's reflection data, cached per process (layouts cannot change while it runs).
typedef struct { const char *owner, *property; int32_t offset; } Field;
enum { WORLD_NET_DRIVER, WORLD_AUTHORITY_GAME_MODE, WORLD_OWNING_GAME_INSTANCE, INSTANCE_LOCAL_PLAYERS,
       PLAYER_CONTROLLER, CONTROLLER_PAWN, ACTOR_ROLE, PAWN_PLAYER_STATE, STATE_ACTIVE_CHARACTER_ID, FIELD_COUNT };
static Field fields[FIELD_COUNT] = {
    {"World", "NetDriver", -1}, {"World", "AuthorityGameMode", -1}, {"World", "OwningGameInstance", -1},
    {"GameInstance", "LocalPlayers", -1}, {"Player", "PlayerController", -1}, {"Controller", "Pawn", -1},
    {"Actor", "Role", -1}, {"Pawn", "PlayerState", -1}, {"BasePlayerState", "ActiveCharacterId", -1},
};
static int32_t field_offset(uintptr_t object, int which) {
    Field *f = &fields[which];
    if (f->offset >= 0) return f->offset;
    char buffer[160];
    uintptr_t cls = ptr(object + OBJ_CLASS);
    for (int depth = 0; cls && depth < 32; depth++, cls = ptr(cls + STRUCT_SUPER)) {
        if (!name(cls, buffer, sizeof(buffer))) return -1;
        if (strcmp(buffer, f->owner)) continue;
        int32_t size = i32(cls + STRUCT_SIZE);
        uintptr_t property = ptr(cls + STRUCT_CHILD_PROPERTIES);
        for (int n = 0; property && n < 4096; n++, property = ptr(property + FFIELD_NEXT)) {
            if (!name_at(property + FFIELD_NAME, buffer, sizeof(buffer)) || strcmp(buffer, f->property)) continue;
            int32_t offset = i32(property + PROPERTY_OFFSET);
            if (offset <= 0 || size <= 0 || offset > size - 1) return -1;
            return f->offset = offset;
        }
        return -1;
    }
    return -1;
}
static uintptr_t field_ptr(uintptr_t object, int which) {
    int32_t offset = object ? field_offset(object, which) : -1;
    return offset < 0 ? 0 : ptr(object + (uintptr_t)offset);
}
static int fields_ready(uintptr_t world) {
    return world && field_offset(world, WORLD_NET_DRIVER) >= 0 && field_offset(world, WORLD_AUTHORITY_GAME_MODE) >= 0 &&
        field_offset(world, WORLD_OWNING_GAME_INSTANCE) >= 0;
}

static uintptr_t find_driver(const char *expected) {
    char buffer[160];
    if (cached_driver && live(cached_driver) && name(cached_driver, buffer, sizeof(buffer)) && !strcmp(buffer, expected) && class_is(cached_driver, "NeoCatHostingDriver_C")) return cached_driver;
    uint32_t count = u32(object_array + 0x24);
    if (!ptr(object_array + 0x10) || count < 1000 || count > 10000000) return 0;
    for (uint32_t i = 0; i < count; i++) {
        uintptr_t object = object_at_with(object_array, i);
        if (object && name(object, buffer, sizeof(buffer)) && !strcmp(buffer, expected) && live(object) && class_is(object, "NeoCatHostingDriver_C")) return cached_driver = object;
    }
    return 0;
}
static uintptr_t world_for(uintptr_t actor) {
    for (int i = 0; actor && i < 12; i++, actor = ptr(actor + OBJ_OUTER))
        if (class_is(actor, "World")) return actor;
    return 0;
}
static uintptr_t hero_for(uintptr_t instance) {
    int32_t offset = field_offset(instance, INSTANCE_LOCAL_PLAYERS);
    if (offset < 0) return 0;
    uintptr_t players = ptr(instance + (uintptr_t)offset);
    if (u32(instance + (uintptr_t)offset + 8) != 1 || !players) return 0;
    uintptr_t player = ptr(players), controller = field_ptr(player, PLAYER_CONTROLLER);
    return field_ptr(controller, CONTROLLER_PAWN);
}
static int initialized_character(uintptr_t hero) {
    uintptr_t state = field_ptr(hero, PAWN_PLAYER_STATE);
    if (!live(state) || !class_is(state, "BasePlayerState")) return 0;
    int32_t offset = field_offset(state, STATE_ACTIVE_CHARACTER_ID);
    if (offset < 0) return 0;
    uintptr_t text = state + (uintptr_t)offset;
    uint32_t length = u32(text + 8);
    return length > 1 && length < 256 && readable(ptr(text), length * 2);
}
static int has_authority(uintptr_t hero, uintptr_t world) {
    int32_t role = field_offset(hero, ACTOR_ROLE);
    return role >= 0 && readable(hero + (uintptr_t)role, 1) && *(unsigned char *)(hero + (uintptr_t)role) == 3 &&
        field_ptr(world, WORLD_AUTHORITY_GAME_MODE) != 0;
}
// Does the function at entry contain a RIP-relative LEA to one of the given addresses?
static int references(uintptr_t entry, const uintptr_t *targets, int target_count) {
    size_t limit = executable(entry);
    if (limit < 16) return 0;
    if (limit > MAX_FUNCTION_SCAN) limit = MAX_FUNCTION_SCAN;
    const unsigned char *code = (const unsigned char *)entry;
    for (size_t i = 0; i + 7 <= limit; i++) {
        // Stop at inter-function padding so a neighbouring function cannot match.
        if (code[i] == 0xcc && i + 1 < limit && code[i + 1] == 0xcc) break;
        if ((code[i] == 0x48 || code[i] == 0x4c) && code[i + 1] == 0x8d && (code[i + 2] & 0xc7) == 0x05) {
            int32_t displacement;
            memcpy(&displacement, code + i + 3, 4);
            uintptr_t target = entry + i + 7 + (intptr_t)displacement;
            for (int t = 0; t < target_count; t++) if (target == targets[t]) return 1;
        }
    }
    return 0;
}
static int listen_strings(uintptr_t *out, int capacity) {
    static const wchar_t needle[] = L"Listen";
    const size_t bytes = sizeof(needle); // includes the terminator, so "ListenServer" does not match
    int count = 0;
    for (uintptr_t page = rdata_lo & ~(uintptr_t)0xfff; page < rdata_hi && count < capacity; page += 0x1000) {
        if (!readable(page, 0x1000)) continue;
        for (uintptr_t at = page; at < page + 0x1000 && count < capacity; at += 2) {
            if (at < rdata_lo + 2 || at + bytes > rdata_hi) continue;
            int inside = at >= page + 2 && at + bytes <= page + 0x1000;
            if (!inside && !readable(at - 2, bytes + 2)) continue;
            uint16_t before; memcpy(&before, (void *)(at - 2), 2);
            if (before == 0 && !memcmp((const void *)at, needle, bytes)) out[count++] = at;
        }
    }
    return count;
}
static uintptr_t listen_function(uintptr_t instance) {
    uintptr_t vtable = ptr(instance);
    if (!vtable) return 0;
    if (vtable == listen_vtable && listen_entry) return listen_entry;
    uintptr_t strings[16];
    int string_count = listen_strings(strings, 16);
    if (!string_count) return 0;
    uintptr_t found = 0;
    for (int slot = 0; slot < MAX_VTABLE_SLOTS; slot++) {
        uintptr_t entry = ptr(vtable + (uintptr_t)slot * 8);
        if (!executable(entry)) break; // past the end of this vtable
        if (!references(entry, strings, string_count)) continue;
        if (found && found != entry) return 0; // ambiguous: refuse rather than call the wrong virtual
        found = entry;
    }
    if (found) { listen_vtable = vtable; listen_entry = found; }
    return found;
}
static const char *world_call(const char *input) {
    if (!locate_globals()) return "error|engine-objects-not-found";
    DWORD current = GetCurrentThreadId();
    if (game_thread && game_thread != current) return "error|wrong-thread";
    game_thread = current;
    char request[256];
    if (!input || strlen(input) >= sizeof(request)) return "error|invalid-request";
    strcpy(request, input);
    char *actor_name = strchr(request, '|');
    if (!actor_name) return "error|invalid-request";
    *actor_name++ = 0;
    uintptr_t actor = find_driver(actor_name), world = world_for(actor);
    if (!actor || !live(world)) return "error|no-local-world";
    if (!fields_ready(world)) return "error|engine-fields-not-found";
    uintptr_t instance = field_ptr(world, WORLD_OWNING_GAME_INSTANCE);
    if (!strcmp(request, "close")) {
        if (!hosted_instance || hosted_instance != instance) return "ok|no-owned-listener";
        uintptr_t entry = live(instance) ? listen_function(instance) : 0;
        if (!entry) return "error|listen-function-not-found";
        ((EnableListenFn)entry)((void *)instance, 0, 0);
        hosted_instance = 0;
        return "ok|listen-on-travel-disabled";
    }
    uintptr_t hero = hero_for(instance);
    if (!live(instance) || !class_is(instance, "GameInstance") || !live(hero) || !class_is(hero, "PlayerCharacter")) return "error|no-native-hero";
    int authority = has_authority(hero, world);
    if (!strcmp(request, "status")) {
        snprintf(reply, sizeof(reply), "ok|%s|%s", field_ptr(world, WORLD_NET_DRIVER) ? "networked" : "standalone", initialized_character(hero) ? "character-ready" : "character-missing");
        return reply;
    }
    int probe = !strcmp(request, "probe_host") && wcsstr(GetCommandLineW(), L"-NeoCatHostProbe") && wcsstr(GetCommandLineW(), L"-userdir=");
    if (strcmp(request, "host") && !probe) return "error|unknown-operation";
    if (!authority || (!initialized_character(hero) && !probe)) return "error|offline-character-required";
    if (field_ptr(world, WORLD_NET_DRIVER)) return "error|already-networked";
    uintptr_t entry = listen_function(instance);
    if (!entry) return "error|listen-function-not-found";
    unsigned char enabled = ((EnableListenFn)entry)((void *)instance, 1, 27877);
    int same = world_for(actor) == world && field_ptr(world, WORLD_OWNING_GAME_INSTANCE) == instance && hero_for(instance) == hero;
    if (!enabled || !field_ptr(world, WORLD_NET_DRIVER)) return "error|listen-not-started";
    hosted_instance = instance;
    snprintf(reply, sizeof(reply), "ok|listening|%s", same ? "world-and-hero-preserved" : "identity-changed");
    return reply;
}
static const char *clipboard_copy(const char *input) {
    if (!input || strncmp(input, "neocat1:tc", 10) || strlen(input) > 2048) return "error|invalid-invite";
    for (const char *p = input + 8; *p; p++) if (!((*p >= 'A' && *p <= 'Z') || (*p >= 'a' && *p <= 'z') || (*p >= '0' && *p <= '9') || *p == '_' || *p == '-')) return "error|invalid-invite";
    int length = MultiByteToWideChar(CP_UTF8, 0, input, -1, NULL, 0);
    HGLOBAL memory = GlobalAlloc(GMEM_MOVEABLE, (size_t)length * sizeof(wchar_t));
    if (!memory) return "error|clipboard";
    wchar_t *data = GlobalLock(memory);
    if (!data) { GlobalFree(memory); return "error|clipboard"; }
    MultiByteToWideChar(CP_UTF8, 0, input, -1, data, length); GlobalUnlock(memory);
    if (!OpenClipboard(NULL)) { GlobalFree(memory); return "error|clipboard-busy"; }
    int ok = EmptyClipboard() && SetClipboardData(CF_UNICODETEXT, memory) != NULL;
    CloseClipboard(); if (!ok) GlobalFree(memory);
    return ok ? "ok" : "error|clipboard";
}
static const char *clipboard_paste(const char *unused) {
    (void)unused;
    static __thread char invitation[2049];
    if (!OpenClipboard(NULL)) return "";
    HANDLE memory = GetClipboardData(CF_UNICODETEXT);
    const wchar_t *text = memory ? GlobalLock(memory) : NULL;
    size_t available = memory ? GlobalSize(memory) / sizeof(wchar_t) : 0;
    invitation[0] = 0;
    if (text && available >= 11 && available <= 100000 && !wcsncmp(text, L"neocat1:tc", 10)) {
        size_t i;
        for (i = 0; i < available && i < sizeof(invitation) - 1 && text[i] && text[i] < 128; i++) invitation[i] = (char)text[i];
        invitation[i] = 0;
        if (i == available || i == sizeof(invitation) - 1 || text[i]) invitation[0] = 0;
    }
    if (text) GlobalUnlock(memory);
    CloseClipboard();
    return invitation;
}
void NeoCatRegisterWorldHost(void) {
    wchar_t path[32768];
    DWORD count = GetModuleFileNameW(NULL, path, 32768);
    if (!count || count >= 32768) return;
    wchar_t *slash = wcsrchr(path, L'\\');
    if (!slash || (size_t)(slash - path) + 12 >= 32768) return;
    wcscpy(slash + 1, L"winmm.dll");
    HMODULE loader = GetModuleHandleW(path);
    RegisterFn register_fn = loader ? (RegisterFn)(void *)GetProcAddress(loader, "NativeLoaderRegister") : NULL;
    if (!register_fn) return;
    register_fn("NeoCat", "world", world_call);
    register_fn("NeoCat", "copy_invite", clipboard_copy);
    register_fn("NeoCat", "paste_invite", clipboard_paste);
}
