// Copyright (c) 2026 Justin Wojciechowski.
// Licensed under the MIT License.

namespace BindingsGeneration;

// A stream's failure type never crosses the ABI. Its producer and factory errors
// both arrive through the existing pull-step error callback.
internal sealed class StreamMethodBridgeAdapter : IMethodBridgeEmitter
{
    public BridgeEmitResult? TryEmit(BridgeEmitterContext context)
    {
        var env = context.MethodEnv;
        var method = env.MethodDecl;
        if (context.ParentDecl is not ClassDecl parent || context.EmissionContext is not { } emission ||
            parent.IsGeneric || parent.IsActor || parent.IsCustomActorIsolated || parent.IsMainActorIsolated ||
            method.IsConstructor || method.IsAsync || method.IsGeneric || method.IsActorIsolated ||
            method.HasVariadicParameter || method.IsConsuming || method.CSSignature.Count == 0 ||
            method.CSSignature[0].SwiftTypeSpec is not NamedTypeSpec { Name:
                AsyncStreamHandler.AsyncStreamTypeName or AsyncStreamHandler.AsyncThrowingStreamTypeName } stream)
            return null;

        var streams = new AsyncStreamHandler(env.TypeDatabase);
        if (!streams.IsSupportedAsyncStream(stream))
            return null;

        var cs = context.CsWriter;
        var swift = context.SwiftWriter;
        var module = parent.SwiftTypeName.Module;
        var owner = parent.SwiftTypeName.ModuleQualifiedName;
        var library = env.TypeDatabase.AsyncLibraryName ?? env.TypeDatabase.GetLibraryPath(module);
        var symbol = $"SBW_StreamOpen_{module}_{EmitterUtility.DeterministicHash8(method.MangledName)}";
        var isStatic = method.MethodType == MethodType.Static;
        var parameters = new List<string>();
        var nativeParameters = new List<string>();
        var swiftParameters = new List<string>();
        var swiftCall = new List<string>();
        var nativeCall = new List<string>();
        var setup = new List<string>();
        var copies = new List<string>();
        if (!isStatic)
        {
            nativeParameters.Add("void* receiver");
            swiftParameters.Add("_ receiver: Swift.UnsafeMutableRawPointer");
            nativeCall.Add("(void*)" + (parent.IsObjCRooted ? LiveHandleExpressions.ObjCSelf() : LiveHandleExpressions.SafeHandle("_handle")));
            copies.Add($"let instance = Swift.Unmanaged<{owner}>.fromOpaque(receiver).takeUnretainedValue()");
        }

        // Only lift arguments whose values can be owned by the lazy Swift factory.
        // Copy each managed list into a Swift array when its enumeration opens.
        foreach (var arg in method.CSSignature.Skip(1))
        {
            if (arg.IsInOut || arg.SwiftTypeSpec is not NamedTypeSpec type)
                return null;
            var name = NameProvider.GetCSharpParameterName(arg);
            var id = $"arg{parameters.Count}";
            var label = CdeclParamMapper.BuildSwiftCallArgLabel(arg);
            swiftCall.Add(label + id);
            if (type.Name is "Swift.Int" or "Swift.Int32")
            {
                var scalar = type.Name == "Swift.Int" ? "nint" : "int";
                parameters.Add($"{scalar} {name}");
                nativeParameters.Add($"{scalar} {id}");
                nativeCall.Add(name);
                swiftParameters.Add($"_ {id}: {type.Name}");
                continue;
            }

            string swiftType;
            if (type.Name == "Swift.String")
            {
                parameters.Add($"string {name}");
                setup.Add($"using var __{id} = new global::Swift.SwiftString({name});");
                swiftType = type.Name;
            }
            else if (type.Name == "Swift.Array" && type.GenericParameters is [NamedTypeSpec element] &&
                !element.ContainsGenericParameters && element.Name.StartsWith(module + ".", StringComparison.Ordinal) &&
                env.TypeDatabase.TryGetTypeRecord(element, out var record) && record.Kind == TypeRecordKind.Struct)
            {
                var managed = "global::" + record.CSharpTypeName.FullyQualifiedName;
                parameters.Add($"global::System.Collections.Generic.IReadOnlyList<{managed}> {name}");
                setup.Add($"using var __{id} = global::Swift.SwiftArray<{managed}>.FromEnumerable({name});");
                swiftType = $"[{element.Name}]";
            }
            else return null;

            nativeParameters.Add($"void* {id}");
            nativeCall.Add($"(void*)__{id}.Payload.DangerousGetHandle()");
            swiftParameters.Add($"_ {id}Ptr: Swift.UnsafeRawPointer");
            copies.Add($"let {id} = {id}Ptr.assumingMemoryBound(to: {swiftType}.self).pointee");
        }

        AsyncStreamEmitter.EmitInfrastructure(cs, swift, module, library, owner, emission);
        AsyncStreamEmitter.EmitElementCallback(cs, stream, streams, symbol);
        var modifier = isStatic ? "static " : "";
        var keepAlive = isStatic ? "" : LiveHandleExpressions.ArgumentKeepAlive("this");
        cs.WriteLines($$"""
            [global::System.Runtime.InteropServices.LibraryImport("{{library}}", EntryPoint = "{{symbol}}")]
            private static unsafe partial IntPtr PInvoke_{{symbol}}({{string.Join(", ", nativeParameters)}});

            public {{modifier}}unsafe IAsyncEnumerable<{{streams.GetCSharpElementType(stream)}}> {{env.CSharpMethodName}}({{string.Join(", ", parameters)}})
            {
                return new global::Swift.SwiftPullAsyncStream<{{streams.GetCSharpInternalChannelElementType(stream)}}>(
                    () => {
                        {{string.Join("\n", setup)}}
                        var __box = PInvoke_{{symbol}}({{string.Join(", ", nativeCall)}});
                        {{keepAlive}}
                        return __box;
                    },
                    static (__box, __key, __ctx) => SBW_StreamPullNext(__box, &{{symbol}}_OnElement, global::Swift.SwiftPullAsyncStream.EndCallback, global::Swift.SwiftPullAsyncStream.ErrorCallback, __key, __ctx),
                    static __key => SBW_CancelTask(__key),
                    static __key => SBW_UnregisterTask(__key));
            }
            """);

        WrapperEmitterHelpers.EmitSwiftAvailability(swift, WrapperEmitterHelpers.MergeAvailability(method.AvailabilityAnnotations, parent));
        var access = isStatic ? owner : "instance";
        var prefix = method.Throws ? "try " : "";
        swift.WriteLines($$"""
            @_cdecl("{{symbol}}")
            public func {{symbol}}({{string.Join(", ", swiftParameters)}}) -> Swift.UnsafeMutableRawPointer {
                {{string.Join("\n", copies)}}
                return _sbwOpenStreamPull { {{prefix}}{{access}}.{{NameProvider.EscapeSwiftKeyword(method.GetSwiftName())}}({{string.Join(", ", swiftCall)}}) }
            }
            """);
        return new BridgeEmitResult("StreamMethod", "Open a fresh Swift iterator for each enumeration.");
    }
}
