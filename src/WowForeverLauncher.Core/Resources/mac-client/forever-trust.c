// SPDX-License-Identifier: GPL-2.0-or-later
// From Revod's work on the native Mac client, used and published with Revod's permission.
// Supplement the game's SSL root discovery with this deployment's CA only.
// Never change a TLS verification result or remove existing certificates.
#include <Security/Security.h>
#include <CoreFoundation/CoreFoundation.h>
#include <pthread.h>
#include <stdio.h>
#include <stdlib.h>
#include <unistd.h>
#include "local-ca.h"

static pthread_once_t once = PTHREAD_ONCE_INIT;
static SecCertificateRef root, leaf;
static void init_certificates(void) {
    CFDataRef r = CFDataCreate(NULL, local_root_der, sizeof(local_root_der));
    CFDataRef l = CFDataCreate(NULL, local_leaf_der, sizeof(local_leaf_der));
    if (r) { root = SecCertificateCreateWithData(NULL, r); CFRelease(r); }
    if (l) { leaf = SecCertificateCreateWithData(NULL, l); CFRelease(l); }
}
static void log_result(const char *message) {
    const char *path = getenv("FOREVER_TRUST_LOG");
    if (!path) return;
    FILE *f = fopen(path, "a");
    if (f) { fprintf(f, "pid=%d %s\n", getpid(), message); fclose(f); }
}
static int system_trusts_deployment(void) {
    pthread_once(&once, init_certificates);
    if (!root || !leaf) return 0;
    const void *certs[] = {leaf, root};
    CFArrayRef chain = CFArrayCreate(NULL, certs, 2, &kCFTypeArrayCallBacks);
    SecPolicyRef policy = SecPolicyCreateSSL(true, CFSTR("trinity.actual.battle.net"));
    SecTrustRef trust = NULL;
    OSStatus rc = SecTrustCreateWithCertificates(chain, policy, &trust);
    // No custom anchors: macOS must independently trust this exact deployment.
    Boolean ok = rc == errSecSuccess && SecTrustEvaluateWithError(trust, NULL);
    if (trust) CFRelease(trust);
    CFRelease(policy); CFRelease(chain);
    return ok;
}
static int is_root_query(CFDictionaryRef q) {
    CFTypeRef cls = CFDictionaryGetValue(q, kSecClass);
    CFTypeRef policy = CFDictionaryGetValue(q, kSecMatchPolicy);
    if (!cls || !CFEqual(cls, kSecClassCertificate) ||
        CFDictionaryGetValue(q, kSecMatchTrustedOnly) != kCFBooleanTrue ||
        CFDictionaryGetValue(q, kSecReturnRef) != kCFBooleanTrue ||
        !CFEqual(CFDictionaryGetValue(q, kSecMatchLimit) ?: kCFNull, kSecMatchLimitAll) ||
        CFDictionaryContainsKey(q, kSecMatchSearchList) ||
        !policy || CFGetTypeID(policy) != SecPolicyGetTypeID()) return 0;
    CFDictionaryRef props = SecPolicyCopyProperties((SecPolicyRef)policy);
    CFTypeRef oid = props ? CFDictionaryGetValue(props, kSecPolicyOid) : NULL;
    int ssl = oid && CFEqual(oid, kSecPolicyAppleSSL);
    if (props) CFRelease(props);
    return ssl;
}
static OSStatus local_root_query(CFDictionaryRef query, CFTypeRef *result) {
    OSStatus rc = SecItemCopyMatching(query, result);
    if (!result || !is_root_query(query) ||
        (rc != errSecSuccess && rc != errSecItemNotFound)) return rc;
    if (rc == errSecSuccess && (!*result || CFGetTypeID(*result) != CFArrayGetTypeID())) return rc;
    if (!system_trusts_deployment()) {
        log_result("CA discovery unchanged: native deployment trust failed");
        return rc;
    }
    CFArrayRef old = rc == errSecSuccess ? (CFArrayRef)*result : NULL;
    if (old && CFArrayContainsValue(old, CFRangeMake(0, CFArrayGetCount(old)), root)) return rc;
    CFMutableArrayRef augmented = old ? CFArrayCreateMutableCopy(NULL, 0, old) :
        CFArrayCreateMutable(NULL, 0, &kCFTypeArrayCallBacks);
    if (!augmented) return rc;
    CFArrayAppendValue(augmented, root);
    if (old) CFRelease(old);
    *result = augmented;
    log_result("Added macOS-trusted, DNS-constrained local CA to SSL root discovery");
    return errSecSuccess;
}
__attribute__((used)) static struct { const void *new_fn; const void *old_fn; }
interpose_root_query __attribute__((section("__DATA,__interpose"))) = {
    (const void *)local_root_query, (const void *)SecItemCopyMatching
};
