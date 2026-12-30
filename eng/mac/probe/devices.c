// Minimal Vulkan 1.0 ABI for a loader-independent count, no Vulkan SDK.
// MoltenVK exposes the portability extension. Opt in to its devices.
#include <dlfcn.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>

typedef struct {
    uint32_t type;
    const void *next;
    uint32_t flags;
    const void *application;
    uint32_t layerCount;
    const char *const *layers;
    uint32_t extensionCount;
    const char *const *extensions;
} InstanceInfo;

int main(int argc, char **argv) {
    if (argc != 2) return 2;
    void *lib = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
    if (!lib) { fprintf(stderr, "%s\n", dlerror()); return 3; }
    int (*create)(const InstanceInfo *, const void *, void **) = dlsym(lib, "vkCreateInstance");
    int (*enumerate)(void *, uint32_t *, void **) = dlsym(lib, "vkEnumeratePhysicalDevices");
    void (*destroy)(void *, const void *) = dlsym(lib, "vkDestroyInstance");
    if (!create || !enumerate || !destroy) return 4;
    const char *extension = "VK_KHR_portability_enumeration";
    InstanceInfo info = {1, NULL, 1, NULL, 0, NULL, 1, &extension};
    void *instance = NULL;
    int result = create(&info, NULL, &instance);
    // Standalone MoltenVK may lack this loader extension (VK_ERROR_EXTENSION_NOT_PRESENT).
    if (result == -7) {
        info.flags = info.extensionCount = 0;
        result = create(&info, NULL, &instance);
    }
    if (result) { fprintf(stderr, "vkCreateInstance: %d\n", result); return 5; }
    uint32_t count = 0;
    result = enumerate(instance, &count, NULL);
    if (!result && count) {
        void **devices = calloc(count, sizeof(*devices));
        if (!devices) { destroy(instance, NULL); return 6; }
        result = enumerate(instance, &count, devices);
        free(devices);
    }
    destroy(instance, NULL);
    printf("{\"VkResult\":%d,\"deviceCount\":%u,\"portability\":%u}\n", result, count, info.flags);
    dlclose(lib);
    return result || !count;
}
