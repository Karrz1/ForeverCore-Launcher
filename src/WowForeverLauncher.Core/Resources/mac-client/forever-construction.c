// SPDX-License-Identifier: GPL-2.0-or-later
// From Revod's work on the native Mac client, used and published with Revod's permission.
// Experimental, exact-build construction hook. No memory discovery or watcher.
// Runtime acceptance in WoW is still pending; mismatches terminate startup.
#include <mach-o/dyld.h>
#include <mach-o/loader.h>
#include <stdarg.h>
#include <stdatomic.h>
#include <stdio.h>
#include <stdlib.h>
#include <unistd.h>
#include "construction-key.h"
#include "arm64-construction-hook.h"
#include "client-profile.h" // Generated privately from hash-verified local artifacts.

typedef void (*initializer)(int, const char *const [], const char *const [],
                            const char *const [], const void *);
typedef int (*extractor)(void *, unsigned char *);
static FILE *log_file;
static uintptr_t main_base;
static initializer first_initializer;
static void **first_slot;
static extractor original_extract;
static void *authorized_return;
static atomic_ullong replacements;

static void log_event(const char *format, ...) {
    if (!log_file) return;
    flockfile(log_file);
    va_list args;
    va_start(args, format);
    vfprintf(log_file, format, args);
    va_end(args);
    fflush(log_file);
    funlockfile(log_file);
}

static void require(int ok, const char *message) {
    if (ok) return;
    log_event("REFUSED: %s\n", message);
    fprintf(stderr, "Experimental construction patch refused startup: %s\n", message);
    _exit(78);
}

static void *address(uintptr_t unslid) {
    require(unslid >= PROFILE_IMAGE_BASE &&
            unslid - PROFILE_IMAGE_BASE <= UINTPTR_MAX - main_base,
            "invalid profile address");
    return (void *)(main_base + unslid - PROFILE_IMAGE_BASE);
}

static void require_single_thread(const char *stage) {
    thread_act_array_t threads = NULL;
    mach_msg_type_number_t count = 0;
    kern_return_t rc = task_threads(mach_task_self(), &threads, &count);
    require(rc == KERN_SUCCESS, "cannot establish startup thread count");
    for (mach_msg_type_number_t i = 0; i < count; ++i)
        mach_port_deallocate(mach_task_self(), threads[i]);
    vm_deallocate(mach_task_self(), (vm_address_t)threads, count * sizeof(*threads));
    log_event("STARTUP stage=%s threads=%u\n", stage, count);
    require(count == 1, "startup is not single-threaded; concurrent code patching is disabled");
}

__attribute__((noinline))
static int extraction_hook(void *certificate, unsigned char *key) {
    void *caller = __builtin_return_address(0);
    int result = original_extract(certificate, key);
    // Only the validated constructor promises a caller-owned key buffer with
    // a region ID at key-4. Never inspect that prefix for unrelated callers.
    if (caller == authorized_return && result == 1) {
        uint32_t region;
        memcpy(&region, key - 4, sizeof(region));
        if (replace_constructing_key(region, key, result) == CONSTRUCTION_REPLACED) {
            unsigned long long total = atomic_fetch_add_explicit(
                &replacements, 1, memory_order_relaxed) + 1;
            log_event("REPLACED region=8 bytes=32 construction_total=%llu\n", total);
        }
    }
    return result;
}

static void after_unpack(int argc, const char *const argv[],
                          const char *const envp[], const char *const apple[], const void *vars) {
    log_event("STARTUP calling original unpack initializer\n");
    first_initializer(argc, argv, envp, apple, vars);
    log_event("STARTUP original unpack initializer returned\n");
    require_single_thread("after-unpack");
    require(memcmp(address(PROFILE_CONSTRUCTOR), PROFILE_CONSTRUCTOR_BYTES,
                   sizeof(PROFILE_CONSTRUCTOR_BYTES)) == 0,
            "decoded constructor differs from the reviewed build");
    require(memcmp(address(PROFILE_EXTRACTOR), PROFILE_EXTRACTOR_BYTES,
                   sizeof(PROFILE_EXTRACTOR_BYTES)) == 0,
            "decoded extractor differs from the reviewed build");
    construction_replace_initializer(first_slot, (void *)first_initializer, require);
    authorized_return = address(PROFILE_AUTHORIZED_RETURN);
    original_extract = (extractor)install_construction_detour(
        address(PROFILE_EXTRACTOR), (void *)extraction_hook, require);
    log_event("INSTALLED construction hook; scanner=disabled; runtime acceptance=pending\n");
}

static void **validated_initializers(const struct mach_header_64 *header) {
    require(header->ncmds == PROFILE_NCMDS && header->sizeofcmds == PROFILE_SIZEOFCMDS,
            "Mach-O command layout differs");
    const unsigned char *cursor = (const void *)(header + 1);
    const unsigned char *end = cursor + header->sizeofcmds;
    int uuid_matches = 0;
    void **slots = NULL;
    for (uint32_t i = 0; i < header->ncmds; ++i) {
        require((size_t)(end - cursor) >= sizeof(struct load_command), "truncated load command");
        const struct load_command *command = (const void *)cursor;
        require(command->cmdsize >= sizeof(*command) && command->cmdsize <= (size_t)(end - cursor),
                "invalid load command length");
        if (command->cmd == LC_UUID) {
            require(command->cmdsize == sizeof(struct uuid_command), "invalid UUID command");
            const struct uuid_command *uuid = (const void *)command;
            uuid_matches = memcmp(uuid->uuid, PROFILE_UUID, sizeof(PROFILE_UUID)) == 0;
        }
        if (command->cmd == LC_SEGMENT_64) {
            require(command->cmdsize >= sizeof(struct segment_command_64), "invalid segment");
            const struct segment_command_64 *segment = (const void *)command;
            require(segment->nsects <= (command->cmdsize - sizeof(*segment)) / sizeof(struct section_64),
                    "invalid section count");
            const struct section_64 *sections = (const void *)(segment + 1);
            for (uint32_t j = 0; j < segment->nsects; ++j) {
                if ((sections[j].flags & SECTION_TYPE) == S_MOD_INIT_FUNC_POINTERS) {
                    require(!slots && sections[j].addr == PROFILE_INIT_ARRAY &&
                            sections[j].size == PROFILE_INIT_COUNT * sizeof(void *),
                            "initializer array differs");
                    slots = address(PROFILE_INIT_ARRAY);
                }
            }
        }
        cursor += command->cmdsize;
    }
    require(cursor == end && uuid_matches && slots, "UUID or initializer layout differs");
    require(slots[0] == address(PROFILE_FIRST_INIT) && slots[1] == address(PROFILE_SECOND_INIT),
            "initializer order differs");
    return slots;
}

__attribute__((constructor))
static void init(void) {
    char executable[4096];
    uint32_t size = sizeof(executable);
    if (_NSGetExecutablePath(executable, &size) != 0) return;
    const char *base = strrchr(executable, '/');
    if (strcmp(base ? base + 1 : executable, "World of Warcraft") != 0) return;
    const char *path = getenv("FOREVER_CONSTRUCTION_LOG");
    require(path && *path, "use the experimental launcher to select a log path");
    log_file = fopen(path, "a");
    require(log_file != NULL, "cannot open construction log");
    log_event("=== experimental construction hook pid=%d build=1.60.1.70374 ===\n", getpid());
    const char *mode = getenv("FOREVER_CONSTRUCTION_EXPERIMENT");
    require(mode && strcmp(mode, "1") == 0, "explicit experimental launch is required");

    const struct mach_header_64 *main_header = NULL;
    for (uint32_t i = 0; i < _dyld_image_count(); ++i) {
        const struct mach_header *candidate = _dyld_get_image_header(i);
        if (candidate && candidate->filetype == MH_EXECUTE) {
            require(!main_header && candidate->magic == MH_MAGIC_64,
                    "main executable identity is ambiguous");
            main_header = (const void *)candidate;
        }
    }
    require(main_header && main_header->cputype == CPU_TYPE_ARM64 &&
            main_header->cpusubtype == CPU_SUBTYPE_ARM64_ALL,
            "expected a native, non-arm64e executable");
    main_base = (uintptr_t)main_header;
    first_slot = validated_initializers(main_header);
    require(memcmp(address(PROFILE_FIRST_INIT), PROFILE_FIRST_INIT_BYTES,
                   sizeof(PROFILE_FIRST_INIT_BYTES)) == 0, "unpack initializer differs");
    require_single_thread("before-unpack");
    first_initializer = (initializer)*first_slot;
    // dyld's initializer enumeration represents targets as image-relative
    // uint32_t offsets. A pointer outside this range would be truncated.
    uintptr_t wrapper = (uintptr_t)after_unpack;
    require(wrapper >= main_base && wrapper - main_base <= UINT32_MAX,
            "initializer wrapper is outside dyld's image-relative offset range");
    construction_replace_initializer(first_slot, (void *)after_unpack, require);
    log_event("STARTUP first initializer wrapped; no scan thread created\n");
}
