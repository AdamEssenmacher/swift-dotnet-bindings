# Firebase AI Logic interoperability spike

This offline Apple Silicon test combines two independent experimental generator changes based on upstream e6385baa5. It requires the stream-method adapter and the static wrapper archive export. No Firebase app credentials are required. It does not enumerate a Firebase response or make a model request.

## Run

Use the .NET 11 Apple 27.3 workload and Xcode 27.3 for the consuming app. Build the combined generator with Nuke first. Use a local copy of the official Firebase Apple SDK 13.3.0 Firebase.zip. The script verifies the archive digest. Run from a shell with the intended Xcode selected.

```sh
generator="$PWD/src/Swift.Bindings/src/bin/Debug/net10.0/Swift.Bindings.dll"
tools/firebase-ai-probe/run.sh "$generator" /path/to/Firebase.zip macos
tools/firebase-ai-probe/run.sh "$generator" /path/to/Firebase.zip ios "$BOOTED_SIMULATOR_UDID"
```

The iOS command installs and launches a test app with bundle identifier org.example.bindingprobe20261230. Each invocation prints a temporary output directory with the generator log, binding report, executable and symbols.

## What this tests

* Supply the existing module database format to map FirebaseCore.FirebaseApp to Firebase.Core.App. This avoids a second managed binding for FIRApp.
* Put the required dependencies beside the source XCFramework for both generator compile passes. The standalone generator may report an inconclusive package verification because its generated project selects an incompatible Apple supplement. The probe builds the emitted source in its own project with explicit versions instead.
* Append only generated Swift objects and thunks to a separate static archive. The normal dynamic verifier still runs. The app consumes the static archive and the original FirebaseAILogic binary, with Core and App Check supplied by their existing packages.
* Route the two generated LibraryImport library names to __Internal in the disposable copy. The script deliberately does not package a NuGet. The generator and SDK still need first-class support for static imports, dependency ownership, native retention and verification of the final linked artifact.
* Check for exactly one FIRApp implementation and default-app storage symbol. Configure a named app, pass it to the full factory, construct a model and chat, and create both lazy streams.

The checks cover Debug on ARM64. Physical devices, release trimming, NativeAOT, other architectures, token propagation and real model responses remain unverified.
