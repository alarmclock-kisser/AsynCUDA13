using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using AsynCUDA13.Shared.Api.Payloads;
using AsynCUDA13.Shared.Interfaces;
using AsynCUDA13.Shared.RuntimeDtos;

namespace AsynCUDA13.Shared.Serialization
{
    public static class DataParser
    {
        /// <summary>
        /// Gets or sets the maximum number of parallel threads to use for parsing. The default value is clamped between 1 and 8, with a default of half the number of processor cores.
        /// </summary>
        public static int ParallelThreads { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

        public static async Task<object[]?> ParseAsync(SimdPayload1D payload, string elementType, IRollingFileMemoryLogger logger)
        {
            var values = await ParseTypedAsync(payload, elementType, logger).ConfigureAwait(false);
            return values?.Cast<object>().ToArray();
        }

        public static async Task<object[][]?> ParseAsync(SimdPayload2D payload, string elementType, IRollingFileMemoryLogger logger)
        {
            var rows = await ParseTypedAsync(payload, elementType, logger).ConfigureAwait(false);
            return rows?.Cast<Array>().Select(row => row.Cast<object>().ToArray()).ToArray();
        }

        /// <summary>
        /// Decodes a runtime-typed payload without boxing its elements. The result remains T[] or T[][].
        /// Accepts CLR short names emitted by the serializer, full names and assembly-qualified names.
        /// </summary>
        public static async Task<Array?> ParseTypedAsync(ISimdPayload payload, string? elementType, IRollingFileMemoryLogger logger)
        {
            ArgumentNullException.ThrowIfNull(payload);
            ArgumentNullException.ThrowIfNull(logger);
            try
            {
                string name = elementType?.Trim() ?? string.Empty;
                Type? type = string.IsNullOrEmpty(name) ? null
                    : ResolveTypeName(name);
                if (type == null)
                {
                    logger.LogError($"[DataParser] Unknown element type: '{elementType}'.");
                    return null;
                }

                var method = typeof(DataParser).GetMethod(nameof(ParseTypedCoreAsync), BindingFlags.Static | BindingFlags.NonPublic)!;
                var task = (Task<Array?>)method.MakeGenericMethod(type).Invoke(null, [payload])!;
                return await task.ConfigureAwait(false);
            }
            catch (ArgumentException ex)
            {
                logger.LogError($"[DataParser] Unsupported element type or payload '{elementType}': {ex.Message}");
                return null;
            }
        }

        private static async Task<Array?> ParseTypedCoreAsync<T>(ISimdPayload payload) where T : unmanaged
        {
            // Reflection does not enforce the unmanaged field restriction for every value type.
            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                throw new ArgumentException($"Element type '{typeof(T)}' contains managed references.");
            }
            return payload switch
            {
                SimdPayload1D oneDimensional => await ParseAsync<T>(oneDimensional).ConfigureAwait(false),
                SimdPayload2D twoDimensional => await ParseAsync<T>(twoDimensional).ConfigureAwait(false),
                _ => throw new ArgumentException("Unsupported payload type.", nameof(payload))
            };
        }


        // --------------------------------------------------------------------------------
        // 1D Deserialization (Zero-Allocation & Paralleles Base64-Slicing)
        // --------------------------------------------------------------------------------
        public static async Task<T[]?> ParseAsync<T>(SimdPayload1D payload) where T : unmanaged
        {
            return payload == null || string.IsNullOrEmpty(payload.Data) ?  [] : await Parse1DAsync<T>(payload.Data);
        }

        public static async Task<T[]> Parse1DAsync<T>(string base64Data) where T : unmanaged
        {
            if (string.IsNullOrEmpty(base64Data))
            {
                return [];
            }

            int totalBytes = GetByteCountFromBase64(base64Data.AsSpan());
            int elementSize = Unsafe.SizeOf<T>();
            int totalElements = totalBytes / elementSize;

            // Einzige Allokation: Das finale Ziel-Array
            T[] result = new T[totalElements];
            int degreeOfParallelism = Math.Max(1, ParallelThreads);

            // Bei kleineren Datenmengen oder 1 Thread sofort im aktuellen Kontext dekodieren
            if (base64Data.Length < 100_000 || degreeOfParallelism == 1)
            {
                Span<Byte> targetBytes = MemoryMarshal.AsBytes(result.AsSpan());
                Convert.TryFromBase64String(base64Data, targetBytes, out _);
                return result;
            }

            // Paralleles Dekodieren direkt in das Ziel-Array
            await Task.Run(() =>
            {
                // Base64 hat Blöcke von 4 Chars (= 3 Bytes). 
                // Slice-Größe muss zwingend durch 4 teilbar sein.
                int rawChunkChars = base64Data.Length / degreeOfParallelism;
                int chunkChars = Math.Max(4, (rawChunkChars / 4) * 4);
                int chunkCount = (int) Math.Ceiling((double) base64Data.Length / chunkChars);

                Parallel.For(0, chunkCount, new ParallelOptions { MaxDegreeOfParallelism = degreeOfParallelism }, chunkIdx =>
                {
                    int startChar = chunkIdx * chunkChars;
                    int countChar = Math.Min(chunkChars, base64Data.Length - startChar);

                    if (countChar <= 0)
                    {
                        return;
                    }

                    int startByte = (startChar / 4) * 3;

                    // Thread-safe Slice auf die Bytes des Ziel-Arrays
                    Span<Byte> targetSlice = MemoryMarshal.AsBytes(result.AsSpan()).Slice(startByte);

                    Convert.TryFromBase64Chars(base64Data.AsSpan(startChar, countChar), targetSlice, out _);
                });
            });

            return result;
        }

        // --------------------------------------------------------------------------------
        // 2D Deserialization (Parallel.ForAsync Workerpool)
        // --------------------------------------------------------------------------------
        public static async Task<T[][]?> ParseAsync<T>(SimdPayload2D payload) where T : unmanaged
        {
            return payload == null || payload.DataChunks == null ?  [] : await Parse2DAsync<T>(payload.DataChunks);
        }

        public static async Task<T[][]> Parse2DAsync<T>(IEnumerable<string> chunks) where T : unmanaged
        {
            string[] chunkArray = chunks as string[] ?? chunks.ToArray();

            if (chunkArray.Length == 0)
            {
                return [];
            }

            T[][] results = new T[chunkArray.Length][];

            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Max(1, ParallelThreads)
            };

            // Async Workerpool über alle 2D-Chunks
            await Parallel.ForAsync(0, chunkArray.Length, options, (i, ct) =>
            {
                string chunkStr = chunkArray[i];

                if (string.IsNullOrEmpty(chunkStr))
                {
                    results[i] = [];
                    return ValueTask.CompletedTask;
                }

                int totalBytes = GetByteCountFromBase64(chunkStr.AsSpan());
                int elementSize = Unsafe.SizeOf<T>();
                int totalElements = totalBytes / elementSize;

                T[] items = new T[totalElements];

                // Direkt ins Chunk-Array dekodieren ohne Zwischen-Byte-Array
                Span<Byte> targetBytes = MemoryMarshal.AsBytes(items.AsSpan());
                Convert.TryFromBase64String(chunkStr, targetBytes, out _);

                results[i] = items;
                return ValueTask.CompletedTask;
            });

            return results;
        }

        // --------------------------------------------------------------------------------
        // Argument Parsing (Convert string arguments to their corresponding type(name)s)
        // --------------------------------------------------------------------------------
        public static object[] ParseArgumentValues(IEnumerable<string>? args, RuntimeKernelInfo? kernelInfo)
        {
            if (kernelInfo == null)
            {
                return args?.Select(arg => (object) arg).ToArray() ?? [];
            }

            // Parse each argument based on the corresponding type in kernelInfo.ArgumentTypes
            return args?.Select((arg, index) =>
            {
                if (index >= kernelInfo.ArgumentTypes.Length)
                {
                    return (object) arg; // Fallback to string if no type info is available
                }
                string argType = kernelInfo.ArgumentTypes[index];
                if (IsPointerTypeName(argType))
                {
                    return ParsePointerValue(arg);
                }

                Type? t = ResolveTypeName(argType);
                if (t == null)
                {
                    return (object) arg; // Fallback to string if type resolution fails
                }
                try
                {
                    if (t == typeof(IntPtr) || t.IsPointer)
                    {
                        return ParsePointerValue(arg);
                    }

                    // Convert the argument to the specified type
                    return Convert.ChangeType(arg, t, System.Globalization.CultureInfo.InvariantCulture);
                }
                catch
                {
                    return (object) arg; // Fallback to string if conversion fails
                }
            }).ToArray() ?? [];
        }

        public static object[] ParseArgumentValues(IEnumerable<string>? args, IEnumerable<Type> types)
        {
            var typeArray = types as Type[] ?? types.ToArray();
            return args?.Select((arg, index) =>
            {
                if (index >= typeArray.Length)
                {
                    return (object) arg; // Fallback to string if no type info is available
                }
                Type t = typeArray[index];
                try
                {
                    if (t == typeof(IntPtr) || t.IsPointer)
                    {
                        return ParsePointerValue(arg);
                    }

                    // Convert the argument to the specified type
                    return Convert.ChangeType(arg, t, System.Globalization.CultureInfo.InvariantCulture);
                }
                catch
                {
                    return (object) arg; // Fallback to string if conversion fails
                }
            }).ToArray() ?? [];
        }

        // --------------------------------------------------------------------------------
        // Argument Parsing (Convert object arguments to their corresponding type(name)s)
        // --------------------------------------------------------------------------------
        public static object[] ParseArgumentValues(IEnumerable<object>? args, RuntimeKernelInfo? kernelInfo)
        {
            if (kernelInfo == null)
            {
                return args?.ToArray() ?? [];
            }
            // Parse each argument based on the corresponding type in kernelInfo.ArgumentTypes
            return args?.Select((arg, index) =>
            {
                if (index >= kernelInfo.ArgumentTypes.Length)
                {
                    return arg; // Fallback to original object if no type info is available
                }
                string argType = kernelInfo.ArgumentTypes[index];
                if (IsPointerTypeName(argType))
                {
                    return arg is IntPtr pointer ? pointer : arg is string pointerText ? ParsePointerValue(pointerText) : IntPtr.Zero;
                }

                Type? t = ResolveTypeName(argType);
                if (t == null)
                {
                    return arg; // Fallback to original object if type resolution fails
                }
                try
                {
                    if (t == typeof(IntPtr) || t.IsPointer)
                    {
                        return arg is IntPtr ptr ? ptr : arg is string pointerText ? ParsePointerValue(pointerText) : IntPtr.Zero;
                    }
                    // Convert the argument to the specified type
                    return Convert.ChangeType(arg, t, System.Globalization.CultureInfo.InvariantCulture);
                }
                catch
                {
                    return arg; // Fallback to original object if conversion fails
                }
            }).ToArray() ?? [];
        }

        public static object[] ParseArgumentValues(IEnumerable<object>? args, IEnumerable<Type> types)
        {
            var typeArray = types as Type[] ?? types.ToArray();
            return args?.Select((arg, index) =>
            {
                if (index >= typeArray.Length)
                {
                    return arg; // Fallback to original object if no type info is available
                }
                Type t = typeArray[index];
                try
                {
                    if (t == typeof(IntPtr) || t.IsPointer)
                    {
                        return arg is IntPtr ptr ? ptr : arg is string pointerText ? ParsePointerValue(pointerText) : IntPtr.Zero;
                    }
                    // Convert the argument to the specified type
                    return Convert.ChangeType(arg, t, System.Globalization.CultureInfo.InvariantCulture);
                }
                catch
                {
                    return arg; // Fallback to original object if conversion fails
                }
            }).ToArray() ?? [];
        }

        private static bool IsPointerTypeName(string typeName)
        {
            return typeName.EndsWith('*') ||
                string.Equals(typeName, nameof(IntPtr), StringComparison.OrdinalIgnoreCase);
        }

        private static IntPtr ParsePointerValue(string value)
        {
            return IntPtr.TryParse(value, out IntPtr pointer) ? pointer : IntPtr.Zero;
        }

        private static Type? ResolveTypeName(string typeName)
        {
            return Type.GetType(typeName, throwOnError: false, ignoreCase: true)
                ?? Type.GetType($"System.{typeName}", throwOnError: false, ignoreCase: true);
        }

        public static Type[] ParseArgumentTypes(IEnumerable<string> typeNames)
        {
            return typeNames.Select(typeName =>
            {
                Type? t = ResolveTypeName(typeName);
                return t ?? typeof(object); // Fallback to object if type resolution fails
            }).ToArray();
        }

        // --------------------------------------------------------------------------------
        // Kernel Name Extraction from Source Code
        // --------------------------------------------------------------------------------
        public static string? ExtractKernelName(string kernelCode)
        {
            if (string.IsNullOrEmpty(kernelCode))
            {
                return null;
            }

            // Simple regex to find the kernel name in the code
            var match = System.Text.RegularExpressions.Regex.Match(kernelCode, @"(?:(?:__global__|__kernel)\s+void)\s+(\w+)\s*\(");
            return match.Success && match.Groups.Count > 1 ? match.Groups[1].Value :  null;
        }

        // --------------------------------------------------------------------------------
        // Argument Type Checking
        // --------------------------------------------------------------------------------
        public static bool AreAllArgumentsString(IEnumerable<object>? args)
        {
            return args != null && args.All(arg => arg is string);
        }

        // --------------------------------------------------------------------------------
        // Hilfsmethode: Exakte Byte-Anzahl aus Base64-string berechnen (inkl. Padding-Check)
        // --------------------------------------------------------------------------------
        private static int GetByteCountFromBase64(ReadOnlySpan<Char> base64)
        {
            if (base64.IsEmpty)
            {
                return 0;
            }

            int padding = 0;
            if (base64[^1] == '=')
            {
                padding++;
            }

            if (base64.Length > 1 && base64[^2] == '=')
            {
                padding++;
            }

            return (base64.Length / 4) * 3 - padding;
        }



    }
}