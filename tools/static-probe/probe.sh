#!/bin/bash
# macOS arm64. Run after Nuke compile. The optional first argument is a generator DLL.
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
generator=${1:-"$root/src/Swift.Bindings/src/bin/Debug/net10.0/Swift.Bindings.dll"}
work=$(mktemp -d)
echo "Probe outputs: $work"
cd "$work"
cat > registry.c <<'C'
static int state;
int *registry_address(void) { return &state; }
C
cat > Registry.h <<'C'
int * _Nonnull registry_address(void);
C
clang -c registry.c -o registry.o
libtool -static -o libRegistry.a registry.o
mkdir -p Registry.framework/{Headers,Modules}
cp libRegistry.a Registry.framework/Registry
cp Registry.h Registry.framework/Headers/
echo 'framework module Registry { header "Registry.h" export * }' > Registry.framework/Modules/module.modulemap
xcodebuild -create-xcframework -framework Registry.framework -output Registry.xcframework
cat > Reader.swift <<'SWIFT'
import Registry
public final class RegistryReader {
    public init() {}
    public static func address() -> UInt { UInt(bitPattern: registry_address()) }
    public static func readValue() -> Int32 { registry_address().pointee }
}
SWIFT
mkdir -p Reader.framework/Modules/Reader.swiftmodule
swiftc -swift-version 5 -parse-as-library -enable-library-evolution -emit-module -emit-library -static \
  -module-name Reader -target arm64-apple-macosx13.0 -F . Reader.swift \
  -emit-module-path Reader.framework/Modules/Reader.swiftmodule/arm64-apple-macos.swiftmodule \
  -emit-module-interface-path Reader.framework/Modules/Reader.swiftmodule/arm64-apple-macos.swiftinterface \
  -o Reader.framework/Reader
xcodebuild -create-xcframework -framework Reader.framework -output Reader.xcframework
export SWIFT_BINDINGS_STATIC_OBJECTS="$work/objects"
dotnet "$generator" --xcframework "$work/Reader.xcframework" --swift-runtime-version 11.1.4 --platform macos --platform-version 27.3 \
  --target-framework net11.0-macos27.3 --framework-dependency "$work/Registry.xcframework" -o "$work/generated"
archive=$(find objects -name libReaderSwiftBindings.a)
image=$(find generated/ReaderSwiftBindings.xcframework -name ReaderSwiftBindings -type f)
address=$(sed -n 's/.*EntryPoint = "\(thunk_[^"]*\)".*/\1/p' generated/Reader.Types.RegistryReader.cs | sed -n '2p')
readValue=$(sed -n 's/.*EntryPoint = "\(thunk_[^"]*\)".*/\1/p' generated/Reader.Types.RegistryReader.cs | sed -n '3p')
cat > main.c <<'C'
#include <stdio.h>
#include <stdint.h>
#include <dlfcn.h>
#include "Registry.h"
int main(int argc, char **argv) {
    if (argc != 4) return 2;
    int *state = registry_address();
    *state = 42;
    void *handle = dlopen(argv[1][0] == '-' ? NULL : argv[1], RTLD_NOW | RTLD_LOCAL);
    if (!handle) { puts(dlerror()); return 3; }
    uintptr_t (*address)(void) = dlsym(handle, argv[2]);
    int (*readValue)(void) = dlsym(handle, argv[3]);
    if (!address || !readValue) return 4;
    int same = address() == (uintptr_t)state;
    printf("%s: same address %d, value %d\n", argv[1], same, readValue());
    return argv[1][0] == '-' ? !(same && readValue() == 42) : (same || readValue() != 0);
}
C
clang -c main.c -o main.o
swiftc main.o libRegistry.a -o dynamic-control
./dynamic-control "$image" "$address" "$readValue"
swiftc main.o libRegistry.a -Xlinker -force_load -Xlinker "$archive" -Xlinker -force_load -Xlinker Reader.framework/Reader -Xlinker -export_dynamic -o static-consumer
./static-consumer - "$address" "$readValue"
