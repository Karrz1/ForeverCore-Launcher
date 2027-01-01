// SPDX-License-Identifier: GPL-2.0-or-later
// From Revod's work on the native Mac client, used and published with Revod's permission.
// Fixed-prologue detour, not a general ARM64 relocator. Caller must establish
// exclusive startup installation, exact artifact identity and target bytes.
#ifndef FOREVER_ARM64_CONSTRUCTION_HOOK_H
#define FOREVER_ARM64_CONSTRUCTION_HOOK_H
#include <libkern/OSCacheControl.h>
#include <mach/mach.h>
#include <mach/mach_vm.h>
#include <stdint.h>
#include <string.h>
#include <sys/mman.h>
#include <unistd.h>

typedef void (*construction_check)(int, const char *);

static void construction_absolute_branch(unsigned char output[16], uintptr_t target) {
    const uint32_t instructions[2] = {0x58000050, 0xd61f0200};
    memcpy(output, instructions, 8); // ldr x16,+8; br x16
    memcpy(output + 8, &target, 8);
}

static vm_prot_t construction_protection(uintptr_t address, size_t length,
                                          construction_check check) {
    mach_vm_address_t region = address;
    mach_vm_size_t size = 0;
    vm_region_basic_info_data_64_t info;
    mach_msg_type_number_t count = VM_REGION_BASIC_INFO_COUNT_64;
    mach_port_t object = MACH_PORT_NULL;
    kern_return_t rc = mach_vm_region(mach_task_self(), &region, &size,
        VM_REGION_BASIC_INFO_64, (vm_region_info_t)&info, &count, &object);
    if (object != MACH_PORT_NULL) mach_port_deallocate(mach_task_self(), object);
    check(rc == KERN_SUCCESS && region <= address && address - region <= size &&
          length <= size - (address - region), "cannot establish target protection");
    return info.protection;
}

static void construction_replace_initializer(void **slot, void *replacement,
                                              construction_check check) {
    size_t page_size = (size_t)getpagesize();
    uintptr_t page = (uintptr_t)slot & ~(page_size - 1);
    check((uintptr_t)slot + sizeof(*slot) <= page + page_size, "initializer spans pages");
    vm_prot_t protection = construction_protection(page, page_size, check);
    check(mach_vm_protect(mach_task_self(), page, page_size, FALSE,
                         VM_PROT_READ | VM_PROT_WRITE | VM_PROT_COPY) == KERN_SUCCESS,
          "cannot make initializer page writable");
    memcpy(slot, &replacement, sizeof(replacement));
    check(mach_vm_protect(mach_task_self(), page, page_size, FALSE, protection) == KERN_SUCCESS,
          "cannot restore initializer page protection");
    check(memcmp(slot, &replacement, sizeof(replacement)) == 0,
          "initializer replacement readback failed");
}

// check() must terminate the process on false. A failure after a protection
// change cannot safely return to an unverified startup path.
static void *install_construction_detour(void *target, void *replacement,
                                           construction_check check) {
    const uint32_t expected[4] = {
        0xd100c3ff, 0xa9014ff4, 0xa9027bfd, 0x910083fd
    };
    check(memcmp(target, expected, 16) == 0, "extractor prologue differs");
    size_t page_size = (size_t)getpagesize();
    uintptr_t page = (uintptr_t)target & ~(page_size - 1);
    check((uintptr_t)target + 16 <= page + page_size, "detour spans pages");
    unsigned char *trampoline = mmap(NULL, page_size, PROT_READ | PROT_WRITE,
                                    MAP_PRIVATE | MAP_ANON, -1, 0);
    check(trampoline != MAP_FAILED, "cannot allocate trampoline");
    memcpy(trampoline, expected, 16);
    construction_absolute_branch(trampoline + 16, (uintptr_t)target + 16);
    check(mprotect(trampoline, page_size, PROT_READ | PROT_EXEC) == 0,
          "cannot make trampoline executable");
    sys_icache_invalidate(trampoline, 32);
    vm_prot_t protection = construction_protection(page, page_size, check);
    check((protection & (VM_PROT_READ | VM_PROT_EXECUTE)) ==
          (VM_PROT_READ | VM_PROT_EXECUTE), "target text is not executable");
    unsigned char branch[16];
    construction_absolute_branch(branch, (uintptr_t)replacement);
    check(mach_vm_protect(mach_task_self(), page, page_size, FALSE,
                         VM_PROT_READ | VM_PROT_WRITE | VM_PROT_COPY) == KERN_SUCCESS,
          "cannot make target text privately writable");
    memcpy(target, branch, 16);
    check(mach_vm_protect(mach_task_self(), page, page_size, FALSE, protection) == KERN_SUCCESS,
          "cannot restore target text protection");
    sys_icache_invalidate(target, 16);
    check(memcmp(target, branch, 16) == 0, "detour readback failed");
    // Retained until process exit. Never unhook/reclaim while callable.
    return trampoline;
}
#endif
