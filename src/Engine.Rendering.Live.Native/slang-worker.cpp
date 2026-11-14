// Development-only isolated Slang worker. Wire values are little-endian 32-bit lengths.
// The parent verifies and read-locks the fixed compiler closure before starting this process.
#define NOMINMAX
#include <windows.h>
#include <fcntl.h>
#include <io.h>
#include <cstdint>
#include <iostream>
#include <limits>
#include <string>
#include "slang.h"
#include "slang-com-ptr.h"

using Slang::ComPtr;
namespace {
bool read32(uint32_t& value) { return bool(std::cin.read(reinterpret_cast<char*>(&value), sizeof(value))); }
bool readText(std::string& value, uint32_t maximum) {
    uint32_t length; if (!read32(length) || length > maximum) return false;
    value.resize(length); return length == 0 || bool(std::cin.read(value.data(), length));
}
void writeBytes(const void* data, size_t length) {
    if (length > std::numeric_limits<uint32_t>::max()) throw std::runtime_error("worker output overflow");
    uint32_t n = static_cast<uint32_t>(length); std::cout.write(reinterpret_cast<const char*>(&n), sizeof(n));
    if (n) std::cout.write(static_cast<const char*>(data), n);
}
void response(uint32_t status, const std::string& diagnostic, const std::string& code, const std::string& reflection) {
    std::cout.write(reinterpret_cast<const char*>(&status), sizeof(status));
    writeBytes(diagnostic.data(), diagnostic.size()); writeBytes(code.data(), code.size()); writeBytes(reflection.data(), reflection.size()); std::cout.flush();
}
}
int wmain(int argc, wchar_t** argv) {
    _setmode(_fileno(stdin), _O_BINARY); _setmode(_fileno(stdout), _O_BINARY);
    if (argc != 2) return 2;
    HMODULE library = LoadLibraryW(argv[1]); if (!library) return 3;
    auto create = reinterpret_cast<decltype(&slang_createGlobalSession2)>(GetProcAddress(library, "slang_createGlobalSession2"));
    auto toJson = reinterpret_cast<decltype(&spReflection_ToJson)>(GetProcAddress(library, "spReflection_ToJson"));
    if (!create || !toJson) return 4;
    {
        SlangGlobalSessionDesc desc{}; ComPtr<slang::IGlobalSession> global;
        if (SLANG_FAILED(create(&desc, global.writeRef()))) return 5;
        const uint32_t ready = 0x31575345; std::cout.write(reinterpret_cast<const char*>(&ready), sizeof(ready)); std::cout.flush();
        uint32_t count = 0;
        for (;;) {
            uint32_t maximum, stage; if (!read32(maximum)) break;
            if (!read32(stage) || maximum == 0 || maximum > 0x7fffffff) return 6;
            std::string root, path, source, entry;
            if (!readText(root, 32768) || !readText(path, 32768) || !readText(source, maximum) || !readText(entry, 1024)) return 7;
            if (source.find('\0') != std::string::npos || root.find('\0') != std::string::npos || path.find('\0') != std::string::npos || entry.find('\0') != std::string::npos) return 8;
            if (count++ == 64) { global.setNull(); if (SLANG_FAILED(create(&desc, global.writeRef()))) return 9; count = 1; }
            ComPtr<slang::ICompileRequest> request;
            if (SLANG_FAILED(global->createCompileRequest(request.writeRef()))) return 10;
            request->setCodeGenTarget(SLANG_SPIRV); request->setTargetProfile(0, global->findProfile("spirv_1_3"));
            request->setOptimizationLevel(SLANG_OPTIMIZATION_LEVEL_NONE); request->setMatrixLayoutMode(SLANG_MATRIX_LAYOUT_COLUMN_MAJOR);
            request->addSearchPath(root.c_str()); int unit = request->addTranslationUnit(SLANG_SOURCE_LANGUAGE_SLANG, nullptr);
            request->addTranslationUnitSourceString(unit, path.c_str(), source.c_str()); request->addEntryPoint(unit, entry.c_str(), static_cast<SlangStage>(stage));
            auto status = request->compile(); std::string log = request->getDiagnosticOutput() ? request->getDiagnosticOutput() : "";
            if (log.size() > maximum) { response(2, "SHADER_PRODUCT_BUDGET", "", ""); continue; }
            if (SLANG_FAILED(status)) { response(1, log, "", ""); continue; }
            size_t size = 0; const void* code = request->getEntryPointCode(0, &size); ComPtr<slang::IBlob> reflection;
            if (!code || !size || size > maximum || SLANG_FAILED(toJson(request->getReflection(), reinterpret_cast<SlangCompileRequest*>(request.get()), reflection.writeRef())) || !reflection || !reflection->getBufferPointer()) {
                response(2, "SHADER_PRODUCT_BUDGET_OR_REFLECTION", "", ""); continue;
            }
            size_t reflectionSize = reflection->getBufferSize();
            const char* reflectionData = static_cast<const char*>(reflection->getBufferPointer());
            while (reflectionSize && reflectionData[reflectionSize - 1] == '\0') --reflectionSize;
            if (!reflectionSize || reflectionSize > maximum) { response(2, "SHADER_PRODUCT_BUDGET", "", ""); continue; }
            response(0, log, std::string(static_cast<const char*>(code), size), std::string(reflectionData, reflectionSize));
        }
    }
    FreeLibrary(library); return 0;
}
