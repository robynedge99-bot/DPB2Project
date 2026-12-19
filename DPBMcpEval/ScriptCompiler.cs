using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using DreamPoeBot.Loki.Common;
using log4net;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace McpEval
{
    /// <summary>
    /// Compiles and executes C# scripts at runtime on .NET 10 (DPB2) using Microsoft.CodeAnalysis.CSharp.
    /// </summary>
    public class ScriptCompiler
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();

        public class ScriptResult
        {
            public bool Success { get; set; }
            public object Result { get; set; }
            public string Error { get; set; }
            public bool IsCompilationError { get; set; }
        }

        public ScriptResult CompileAndExecute(string code, string className = "Script", IEnumerable<string> userAssemblies = null)
        {
            try
            {
                var syntaxTree = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Latest));
                var references = new List<MetadataReference>();
                var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        if (asm.IsDynamic || string.IsNullOrWhiteSpace(asm.Location) || !File.Exists(asm.Location))
                            continue;
                        if (seenPaths.Add(asm.Location))
                        {
                            references.Add(MetadataReference.CreateFromFile(asm.Location));
                        }
                    }
                    catch
                    {
                        // Ignore dynamic or inaccessible assemblies
                    }
                }

                if (userAssemblies != null)
                {
                    foreach (var extra in userAssemblies)
                    {
                        if (!string.IsNullOrWhiteSpace(extra) && File.Exists(extra) && seenPaths.Add(extra))
                        {
                            references.Add(MetadataReference.CreateFromFile(extra));
                        }
                    }
                }

                var compilation = CSharpCompilation.Create(
                    $"McpEvalScript_{Guid.NewGuid():N}",
                    new[] { syntaxTree },
                    references,
                    new CSharpCompilationOptions(
                        OutputKind.DynamicallyLinkedLibrary,
                        optimizationLevel: OptimizationLevel.Release,
                        platform: Platform.X64));

                using var peStream = new MemoryStream();
                var emitResult = compilation.Emit(peStream);

                if (!emitResult.Success)
                {
                    var sb = new StringBuilder();
                    foreach (var diag in emitResult.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error))
                    {
                        var lineSpan = diag.Location.GetLineSpan();
                        sb.AppendFormat(
                            "Line {0}, Error {1}: {2}",
                            lineSpan.StartLinePosition.Line + 1,
                            diag.Id,
                            diag.GetMessage());
                        sb.AppendLine();
                    }

                    return new ScriptResult
                    {
                        Success = false,
                        Error = sb.ToString(),
                        IsCompilationError = true
                    };
                }

                peStream.Seek(0, SeekOrigin.Begin);
                var alc = new AssemblyLoadContext($"McpEvalContext_{Guid.NewGuid():N}", isCollectible: true);
                try
                {
                    var compiledAssembly = alc.LoadFromStream(peStream);
                    var type = compiledAssembly.GetType(className)
                               ?? compiledAssembly.GetTypes().FirstOrDefault(t => t.Name == className);
                    if (type == null)
                    {
                        return new ScriptResult
                        {
                            Success = false,
                            Error = $"Class '{className}' not found in compiled assembly.",
                            IsCompilationError = false
                        };
                    }

                    var executeMethod = type.GetMethod("Execute", BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                    if (executeMethod == null)
                    {
                        return new ScriptResult
                        {
                            Success = false,
                            Error = $"Method 'Execute' not found on class '{className}'.",
                            IsCompilationError = false
                        };
                    }

                    var instance = executeMethod.IsStatic ? null : Activator.CreateInstance(type);
                    var output = executeMethod.Invoke(instance, Array.Empty<object>());

                    // Serialize INSIDE the collectible ALC scope using an isolated ContractResolver
                    // so Newtonsoft.Json's global static contract cache never pins the dynamic assembly.
                    string serialized;
                    if (output == null)
                    {
                        serialized = "null";
                    }
                    else if (output is string s)
                    {
                        serialized = s;
                    }
                    else
                    {
                        try
                        {
                            var isolatedSettings = new Newtonsoft.Json.JsonSerializerSettings
                            {
                                ReferenceLoopHandling = Newtonsoft.Json.ReferenceLoopHandling.Ignore,
                                MaxDepth = 5,
                                ContractResolver = new Newtonsoft.Json.Serialization.DefaultContractResolver()
                            };
                            serialized = Newtonsoft.Json.JsonConvert.SerializeObject(output, Newtonsoft.Json.Formatting.Indented, isolatedSettings);
                        }
                        catch
                        {
                            serialized = output.ToString();
                        }
                    }

                    return new ScriptResult
                    {
                        Success = true,
                        Result = serialized
                    };
                }
                finally
                {
                    alc.Unload();
                }
            }
            catch (Exception ex)
            {
                Log.Error("[McpEval] Script execution error:", ex);
                return new ScriptResult
                {
                    Success = false,
                    Error = ex.ToString(),
                    IsCompilationError = false
                };
            }
        }
    }
}
