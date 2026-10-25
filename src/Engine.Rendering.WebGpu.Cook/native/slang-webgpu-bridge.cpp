#include "slang.h"
#include "slang-com-ptr.h"
#include <algorithm>
#include <cstdint>
#include <list>
#include <memory>
#include <new>
#include <stdexcept>
#include <string>
#ifndef EG_SLANG_HEADER_SHA256
#error Build through eng/build-webgpu-slang-bridge.ps1 to stamp the fixed Slang header identity.
#endif
#define EG_STRINGIZE_IMPL(value) #value
#define EG_STRINGIZE(value) EG_STRINGIZE_IMPL(value)

namespace {
using Slang::ComPtr;
struct Module {
    std::string key;
    ComPtr<slang::ISession> session;
    ComPtr<slang::IModule> module;
};
struct Service {
    decltype(&slang_createGlobalSession2) createGlobal = nullptr;
    decltype(&spReflection_ToJson) reflectionToJson = nullptr;
    ComPtr<slang::IGlobalSession> global;
    std::list<Module> modules;
    int frontendSinceRecycle = 0;
};
struct Result {
    int status = -1, frontend = 0, links = 0, emissions = 0, retained = 0, recycles = 0;
    std::string diagnostics, code, reflection;
};
void append(Result& result, slang::IBlob* blob) {
    if (blob && blob->getBufferSize()) {
        result.diagnostics.append(static_cast<const char*>(blob->getBufferPointer()), blob->getBufferSize());
        while (!result.diagnostics.empty() && result.diagnostics.back() == '\0') result.diagnostics.pop_back();
        result.diagnostics += '\n';
    }
}
std::string bytes(slang::IBlob* blob) {
    std::string value(static_cast<const char*>(blob->getBufferPointer()), blob->getBufferSize());
    while (!value.empty() && value.back() == '\0') value.pop_back();
    return value;
}
void global(Service& service) {
    SlangGlobalSessionDesc desc{};
    if (SLANG_FAILED(service.createGlobal(&desc, service.global.writeRef()))) throw std::runtime_error("Unable to create Slang global session.");
}
void checked(SlangResult status, Result& result, slang::IBlob* diagnostics, const char* operation) {
    append(result, diagnostics);
    if (SLANG_FAILED(status)) throw std::runtime_error(operation);
}
}

// Versioned C ABI; the managed owner serializes all frontend/link operations and disposal.
extern "C" __declspec(dllexport) int eg_slang_abi() { return 3; }
extern "C" __declspec(dllexport) const char* eg_slang_header_sha256() { return EG_STRINGIZE(EG_SLANG_HEADER_SHA256); }
extern "C" __declspec(dllexport) Service* eg_slang_create(decltype(&slang_createGlobalSession2) createGlobal,
    decltype(&spReflection_ToJson) reflectionToJson) noexcept {
    try { if (!createGlobal || !reflectionToJson) return nullptr;
        auto service = std::make_unique<Service>(); service->createGlobal = createGlobal; service->reflectionToJson = reflectionToJson;
        global(*service); return service.release(); }
    catch (...) { return nullptr; }
}
extern "C" __declspec(dllexport) void eg_slang_destroy(Service* service) noexcept { delete service; }
extern "C" __declspec(dllexport) void eg_slang_result_destroy(Result* result) noexcept { delete result; }
extern "C" __declspec(dllexport) const char* eg_slang_result_data(Result* result, int kind, int* size) noexcept {
    const auto& value = kind == 1 ? result->code : kind == 2 ? result->reflection : result->diagnostics;
    *size = static_cast<int>(value.size()); return value.data();
}
extern "C" __declspec(dllexport) int eg_slang_result_count(Result* result, int kind) noexcept {
    switch (kind) { case 0: return result->status; case 1: return result->frontend; case 2: return result->links;
        case 3: return result->emissions; case 4: return result->retained; case 5: return result->recycles; default: return -1; }
}
extern "C" __declspec(dllexport) Result* eg_slang_compile(Service* service, const char* key,
    const char* sourceRoot, const char* sourcePath, const char* source, const char* entryName, int stage) noexcept {
    std::unique_ptr<Result> result(new(std::nothrow) Result());
    if (!result) return nullptr;
    try {
        auto found = std::find_if(service->modules.begin(), service->modules.end(), [key](const Module& m) { return m.key == key; });
        if (found == service->modules.end()) {
            // A global compiler can keep internal allocator/caches. Recycle after a bounded number
            // of new source closures, in addition to keeping at most eight live source sessions.
            if (service->frontendSinceRecycle >= 64) {
                service->modules.clear(); service->global.setNull(); global(*service);
                service->frontendSinceRecycle = 0; result->recycles = 1;
            }
            slang::CompilerOptionEntry option{};
            option.name = slang::CompilerOptionName::Optimization;
            option.value.kind = slang::CompilerOptionValueKind::Int;
            option.value.intValue0 = SLANG_OPTIMIZATION_LEVEL_HIGH;
            slang::TargetDesc target{}; target.format = SLANG_WGSL;
            target.compilerOptionEntries = &option; target.compilerOptionEntryCount = 1;
            const char* paths[] = { sourceRoot };
            slang::SessionDesc desc{}; desc.targets = &target; desc.targetCount = 1;
            desc.defaultMatrixLayoutMode = SLANG_MATRIX_LAYOUT_COLUMN_MAJOR; // slangc default
            desc.searchPaths = paths; desc.searchPathCount = 1;
            Module module; module.key = key;
            checked(service->global->createSession(desc, module.session.writeRef()), *result, nullptr, "createSession failed.");
            ComPtr<slang::IBlob> diagnostics;
            const std::string name = "engine_webgpu_" + module.key;
            result->frontend = 1; ++service->frontendSinceRecycle;
            module.module = module.session->loadModuleFromSourceString(name.c_str(), sourcePath, source, diagnostics.writeRef());
            append(*result, diagnostics);
            if (!module.module) throw std::runtime_error("loadModuleFromSourceString failed.");
            service->modules.push_front(std::move(module));
            if (service->modules.size() > 8) service->modules.pop_back();
            found = service->modules.begin();
        } else {
            service->modules.splice(service->modules.begin(), service->modules, found);
            found = service->modules.begin();
        }
        ComPtr<slang::IBlob> diagnostics;
        ComPtr<slang::IEntryPoint> entry;
        auto status = found->module->findAndCheckEntryPoint(entryName, static_cast<SlangStage>(stage), entry.writeRef(), diagnostics.writeRef());
        checked(status, *result, diagnostics, "findAndCheckEntryPoint failed.");
        slang::IComponentType* parts[] = { found->module.get(), entry.get() };
        ComPtr<slang::IComponentType> composite, linked;
        diagnostics.setNull();
        status = found->session->createCompositeComponentType(parts, 2, composite.writeRef(), diagnostics.writeRef());
        checked(status, *result, diagnostics, "createCompositeComponentType failed.");
        diagnostics.setNull(); result->links = 1;
        status = composite->link(linked.writeRef(), diagnostics.writeRef());
        checked(status, *result, diagnostics, "link failed.");
        ComPtr<slang::IBlob> code, reflection;
        diagnostics.setNull(); result->emissions = 1;
        status = linked->getEntryPointCode(0, 0, code.writeRef(), diagnostics.writeRef());
        checked(status, *result, diagnostics, "getEntryPointCode failed.");
        diagnostics.setNull(); auto layout = linked->getLayout(0, diagnostics.writeRef()); append(*result, diagnostics);
        if (!layout) throw std::runtime_error("getLayout failed.");
        checked(service->reflectionToJson(reinterpret_cast<SlangReflection*>(layout), nullptr, reflection.writeRef()),
            *result, nullptr, "reflection toJson failed.");
        result->code = bytes(code); result->reflection = bytes(reflection); result->status = 0;
    } catch (const std::exception& exception) { result->diagnostics += exception.what(); }
      catch (...) { result->diagnostics += "Unexpected native compiler failure."; }
    result->retained = static_cast<int>(service->modules.size());
    return result.release();
}
