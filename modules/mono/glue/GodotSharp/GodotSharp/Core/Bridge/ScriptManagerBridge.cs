#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Runtime.Serialization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Godot.NativeInterop;

namespace Godot.Bridge
{
    // TODO: Make class internal once we replace LookupScriptsInAssembly (the only public member) with source generators
    public static partial class ScriptManagerBridge
    {
        private static ConcurrentDictionary<AssemblyLoadContext, ConcurrentDictionary<Type, byte>>
            _alcData = new();

        private static readonly ConcurrentDictionary<string, string> _sourceFilePaths = new();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void OnAlcUnloading(AssemblyLoadContext alc)
        {
            if (_alcData.TryRemove(alc, out var typesInAlc))
            {
                foreach (var type in typesInAlc.Keys)
                {
                    _pathTypeBiMap.TryGetScriptPath(type, out string? scriptPath);

                    if (_scriptTypeBiMap.RemoveByScriptType(type, out IntPtr scriptPtr) &&
                        (scriptPath == null ||
                         scriptPath.StartsWith("csharp://", StringComparison.Ordinal)))
                    {
                        // For scripts without a path, we need to keep the class qualified name for reloading
                        _scriptDataForReload.TryAdd(scriptPtr,
                            (type.Assembly.GetName().Name, type.FullName ?? type.ToString()));
                    }

                    // Clean up source file path mappings for this type's script path.
                    if (scriptPath != null)
                    {
                        _sourceFilePaths.TryRemove(scriptPath, out _);
                    }

                    _pathTypeBiMap.RemoveByScriptType(type);
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddTypeForAlcReloading(Type type)
        {
            var alc = AssemblyLoadContext.GetLoadContext(type.Assembly);
            if (alc == null)
                return;

            var typesInAlc = _alcData.GetOrAdd(alc,
                static alc =>
                {
                    alc.Unloading += OnAlcUnloading;
                    return new();
                });
            typesInAlc.TryAdd(type, 0);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void TrackAlcForUnloading(AssemblyLoadContext alc)
        {
            _ = _alcData.GetOrAdd(alc,
                static alc =>
                {
                    alc.Unloading += OnAlcUnloading;
                    return new();
                });
        }

        private static ScriptTypeBiMap _scriptTypeBiMap = new();
        private static PathScriptTypeBiMap _pathTypeBiMap = new();

        private static ConcurrentDictionary<IntPtr, (string? assemblyName, string classFullName)>
            _scriptDataForReload = new();

        private const string AssemblyRemapSetting = "dotnet/project/assembly_remap";
        private const string AssemblyListSetting = "dotnet/project/assembly_list";

        [UnmanagedCallersOnly]
        internal static void FrameCallback()
        {
            try
            {
                Dispatcher.DefaultGodotTaskScheduler?.Activate();
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe IntPtr CreateManagedForGodotObjectBinding(godot_string_name* nativeTypeName,
            IntPtr godotObject)
        {
            try
            {
                using var stringName = StringName.CreateTakingOwnershipOfDisposableValue(
                    NativeFuncs.godotsharp_string_name_new_copy(CustomUnsafe.AsRef(nativeTypeName)));
                string nativeTypeNameStr = stringName.ToString();

                var instance = Constructors.Invoke(nativeTypeNameStr, godotObject);

                return GCHandle.ToIntPtr(CustomGCHandle.AllocStrong(instance));
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
                return IntPtr.Zero;
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe godot_bool CreateManagedForGodotObjectScriptInstance(IntPtr scriptPtr,
            IntPtr godotObject,
            godot_variant** args, int argCount)
        {
            // TODO: Optimize with source generators and delegate pointers.

            try
            {
                // Performance is not critical here as this will be replaced with source generators.
                Type scriptType = _scriptTypeBiMap.GetScriptType(scriptPtr);

                Debug.Assert(!scriptType.IsAbstract,
                    $"Cannot create script instance. The class '{scriptType.FullName}' is abstract.");

                var ctor = scriptType
                    .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                    .Where(c => c.GetParameters().Length == argCount)
                    .FirstOrDefault();

                if (ctor == null)
                {
                    if (argCount == 0)
                    {
                        throw new MissingMemberException(
                            $"Cannot create script instance. The class '{scriptType.FullName}' does not define a parameterless constructor.");
                    }
                    else
                    {
                        throw new MissingMemberException(
                            $"The class '{scriptType.FullName}' does not define a constructor that takes {argCount} parameters.");
                    }
                }

                var obj = (GodotObject)RuntimeHelpers.GetUninitializedObject(scriptType);

                var parameters = ctor.GetParameters();
                int paramCount = parameters.Length;

                var invokeParams = new object?[paramCount];

                for (int i = 0; i < paramCount; i++)
                {
                    invokeParams[i] = DelegateUtils.RuntimeTypeConversionHelper.ConvertToObjectOfType(
                        *args[i], parameters[i].ParameterType);
                }

                obj.NativePtr = godotObject;

                _ = ctor.Invoke(obj, invokeParams);

                return godot_bool.True;
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
                return godot_bool.False;
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void GetScriptNativeName(IntPtr scriptPtr, godot_string_name* outRes)
        {
            try
            {
                // Performance is not critical here as this will be replaced with source generators.
                if (!_scriptTypeBiMap.TryGetScriptType(scriptPtr, out Type? scriptType))
                {
                    *outRes = default;
                    return;
                }

                var nativeName = GodotObject.InternalGetClassNativeBaseName(scriptType);

                if (nativeName == null)
                {
                    *outRes = default;
                    return;
                }

                *outRes = NativeFuncs.godotsharp_string_name_new_copy((godot_string_name)nativeName.NativeValue);
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
                *outRes = default;
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void GetGlobalClassName(godot_string* scriptPath, godot_string* outBaseType,
            godot_string* outIconPath, godot_bool* outIsAbstract, godot_bool* outIsTool, godot_string* outClassName)
        {
            // This method must always return the outBaseType for every script, even if the script is
            // not a global class. But if the script is not a global class it must return an empty
            // outClassName string since it should not have a name.
            string scriptPathStr = Marshaling.ConvertStringToManaged(*scriptPath);
            Debug.Assert(!string.IsNullOrEmpty(scriptPathStr), "Script path can't be empty.");

            if (!_pathTypeBiMap.TryGetScriptType(scriptPathStr, out Type? scriptType))
            {
                // Script at the given path does not exist, or it's not a C# type.
                // This is fine, it may be a path to a generic script and those can't be global classes.
                *outClassName = default;
                return;
            }

            if (outIconPath != null)
            {
                IconAttribute? iconAttr = scriptType.GetCustomAttributes(inherit: false)
                    .OfType<IconAttribute>()
                    .FirstOrDefault();

                if (!string.IsNullOrEmpty(iconAttr?.Path))
                {
                    string iconPath = iconAttr.Path.IsAbsolutePath()
                        ? iconAttr.Path.SimplifyPath()
                        : scriptPathStr.GetBaseDir().PathJoin(iconAttr.Path).SimplifyPath();
                    *outIconPath = Marshaling.ConvertStringToNative(iconPath);
                }
            }

            if (outBaseType != null)
            {
                bool foundGlobalBaseScript = false;

                Type native = GodotObject.InternalGetClassNativeBase(scriptType);
                Type? top = scriptType.BaseType;

                while (top != null && top != native)
                {
                    if (IsGlobalClass(top))
                    {
                        *outBaseType = Marshaling.ConvertStringToNative(top.Name);
                        foundGlobalBaseScript = true;
                        break;
                    }

                    top = top.BaseType;
                }

                if (!foundGlobalBaseScript)
                {
                    string nativeName = native.GetCustomAttribute<GodotClassNameAttribute>(false)?.Name ?? native.Name;
                    *outBaseType = Marshaling.ConvertStringToNative(nativeName);
                }
            }

            if (outIsAbstract != null)
            {
                *outIsAbstract = scriptType.IsAbstract.ToGodotBool();
            }

            if (outIsTool != null)
            {
                *outIsTool = Attribute.IsDefined(scriptType, typeof(ToolAttribute)).ToGodotBool();
            }

            if (!IsGlobalClass(scriptType))
            {
                // Scripts that are not global classes should not have a name.
                // Return an empty string to prevent the class from being registered
                // as a global class in the editor.
                *outClassName = default;
                return;
            }

            *outClassName = Marshaling.ConvertStringToNative(scriptType.Name);

            static bool IsGlobalClass(Type scriptType) =>
                scriptType.IsDefined(typeof(GlobalClassAttribute), inherit: false);
        }

        [UnmanagedCallersOnly]
        internal static void SetGodotObjectPtr(IntPtr gcHandlePtr, IntPtr newPtr)
        {
            try
            {
                var target = (GodotObject?)GCHandle.FromIntPtr(gcHandlePtr).Target;
                if (target != null)
                    target.NativePtr = newPtr;
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
            }
        }

        /// <summary>
        /// Looks up Godot script types in direct project dependencies. In editor/debug runs,
        /// this reads the main C# project file and stores successfully loaded assemblies in
        /// project settings. Exported games use the stored list because the project file isn't
        /// available there.
        /// </summary>
        public static unsafe void LookupScriptsInReferencedAssemblies(Assembly mainAssembly,
            string? assemblyPath = null)
        {
            var mainAssemblyName = mainAssembly.GetName().Name ?? string.Empty;
            var alc = AssemblyLoadContext.GetLoadContext(mainAssembly);
            if (alc == null)
                return;

            string effectivePath = assemblyPath ?? mainAssembly.Location;
            if (string.IsNullOrEmpty(effectivePath))
            {
                string baseDir = AppContext.BaseDirectory;
                string candidate = Path.Combine(baseDir, (mainAssembly.GetName().Name ?? "project") + ".dll");
                if (File.Exists(candidate))
                    effectivePath = candidate;
            }
            if (string.IsNullOrEmpty(effectivePath))
                return;

            string? assemblyDir = Path.GetDirectoryName(effectivePath);
            if (string.IsNullOrEmpty(assemblyDir) || !Directory.Exists(assemblyDir))
                return;

            if (AlcReloadCfg.IsAlcReloadingEnabled)
                RecordAssemblyTime(mainAssembly, effectivePath);

            bool canUpdateAssemblyList = TryGetProjectCsProjPath(mainAssemblyName, out string? csprojPath);
            List<string> assemblyNames;
            if (canUpdateAssemblyList)
            {
                assemblyNames = GetReferencedAssemblyNamesFromProject(csprojPath!);
            }
            else
            {
                assemblyNames = GetStoredReferencedAssemblyNames();
            }

            if (assemblyNames.Count == 0)
                return;

            var externalScriptTypes = new List<Type>();
            var loadedScriptAssemblies = new SortedSet<string>(StringComparer.Ordinal);

            foreach (string assemblyName in assemblyNames)
            {
                if (IsIgnoredReferencedAssembly(assemblyName, mainAssemblyName))
                {
                    continue;
                }

                Assembly depAssembly;
                try
                {
                    depAssembly = alc.LoadFromAssemblyName(new AssemblyName(assemblyName));
                }
                catch (BadImageFormatException)
                {
                    continue;
                }
                catch (Exception)
                {
                    //if (OS.IsStdOutVerbose())
                    //Console.Error.WriteLine($"[.NET] Failed to load '{assemblyName}'.");
                    continue;
                }

                var hasScriptsAttr = depAssembly.GetCustomAttributes(inherit: false)
                    .OfType<AssemblyHasScriptsAttribute>()
                    .FirstOrDefault();

                if (hasScriptsAttr == null)
                    continue;

                if (AlcReloadCfg.IsAlcReloadingEnabled)
                    RecordAssemblyTime(depAssembly, Path.Combine(assemblyDir, assemblyName + ".dll"));

                LookupScriptsInAssembly(depAssembly, externalScriptTypes);
                loadedScriptAssemblies.Add(depAssembly.GetName().Name ?? assemblyName);
            }

            if (canUpdateAssemblyList)
            {
                UpdateStoredReferencedAssemblyNames(loadedScriptAssemblies);
            }

            if (!NativeFuncs.godotsharp_dotnet_module_is_initialized().ToBool() || !Engine.IsEditorHint()) return;

            foreach (var scriptType in externalScriptTypes)
            {
                if (!_pathTypeBiMap.TryGetScriptPath(scriptType, out string? scriptPath))
                    continue;

                godot_ref scriptRef = default;
                try
                {
                    using godot_string scriptPathNative = Marshaling.ConvertStringToNative(scriptPath);
                    NativeFuncs.godotsharp_internal_script_load(scriptPathNative, &scriptRef);
                }
                catch (Exception)
                {
                    //if (OS.IsStdOutVerbose())
                    //Console.Error.WriteLine($"[.NET] Failed to load script '{scriptPath}': {e.Message}");
                }
                finally
                {
                    scriptRef.Dispose();
                }
            }
        }

        private static bool TryGetProjectCsProjPath(string mainAssemblyName, [NotNullWhen(true)] out string? csprojPath)
        {
            csprojPath = null;
            string projectAssemblyName = GetProjectSettingString("dotnet/project/assembly_name");
            if (string.IsNullOrEmpty(projectAssemblyName))
                projectAssemblyName = mainAssemblyName;

            if (string.IsNullOrEmpty(projectAssemblyName))
                return false;

            string projectDirectory = GetProjectSettingString("dotnet/project/project_directory");
            if (string.IsNullOrEmpty(projectDirectory))
            {
                projectDirectory = "res://";
            }
            else if (!projectDirectory.StartsWith("res://", StringComparison.Ordinal))
            {
                projectDirectory = "res://" + projectDirectory;
            }

            string candidate = Path.Combine(ProjectSettingsGlobalizePath(projectDirectory),
                projectAssemblyName + ".csproj");
            if (!File.Exists(candidate))
                return false;

            csprojPath = candidate;
            return true;
        }

        private static string GetProjectSettingString(string settingName)
        {
            if (!ProjectSettingsHasSetting(settingName))
                return string.Empty;

            using Variant value = ProjectSettingsGetSetting(settingName);
            return value.VariantType == Variant.Type.String ? value.AsString() : string.Empty;
        }

        private static List<string> GetReferencedAssemblyNamesFromProject(string csprojPath)
        {
            var remap = GetAssemblyRemap();
            var assemblyNames = new SortedSet<string>(StringComparer.Ordinal);

            XDocument projectXml;
            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit };
                using var reader = XmlReader.Create(csprojPath, settings);
                projectXml = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            }
            catch (Exception)
            {
                return assemblyNames.ToList();
            }

            foreach (var item in projectXml.Descendants().Where(static e => e.Name.LocalName == "ProjectReference"))
            {
                string reference = GetReferenceIdentity(item);
                if (string.IsNullOrEmpty(reference))
                    continue;

                string name = Path.GetFileNameWithoutExtension(reference);
                AddRemappedAssemblyNames(assemblyNames, remap, name);
            }

            foreach (var item in projectXml.Descendants().Where(static e => e.Name.LocalName == "PackageReference"))
            {
                string name = GetReferenceIdentity(item);
                AddRemappedAssemblyNames(assemblyNames, remap, name);
            }

            return assemblyNames.ToList();
        }

        private static string GetReferenceIdentity(XElement item)
        {
            string? include = item.Attribute("Include")?.Value;
            if (!string.IsNullOrWhiteSpace(include))
                return include.Trim();

            string? update = item.Attribute("Update")?.Value;
            if (!string.IsNullOrWhiteSpace(update))
                return update.Trim();

            return string.Empty;
        }

        private static Dictionary<string, string[]> GetAssemblyRemap()
        {
            var remap = new Dictionary<string, string[]>(StringComparer.Ordinal);
            if (!ProjectSettingsHasSetting(AssemblyRemapSetting))
                return remap;

            using Variant value = ProjectSettingsGetSetting(AssemblyRemapSetting);
            if (value.VariantType != Variant.Type.Dictionary)
                return remap;

            using var dictionary = value.AsGodotDictionary();
            foreach (var entry in dictionary)
            {
                string key = entry.Key.AsString();
                if (string.IsNullOrWhiteSpace(key))
                    continue;

                string[] mappedNames = entry.Value.VariantType switch
                {
                    Variant.Type.String => new[] { entry.Value.AsString() },
                    Variant.Type.PackedStringArray => entry.Value.AsStringArray(),
                    Variant.Type.Array => GetStringArray(entry.Value),
                    _ => Array.Empty<string>(),
                };

                mappedNames = mappedNames
                    .Where(static name => !string.IsNullOrWhiteSpace(name))
                    .Select(static name => name.Trim())
                    .ToArray();

                if (mappedNames.Length > 0)
                    remap[key.Trim()] = mappedNames;
            }

            return remap;
        }

        private static void AddRemappedAssemblyNames(SortedSet<string> assemblyNames,
            Dictionary<string, string[]> remap, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return;

            if (remap.TryGetValue(name, out string[]? mappedNames))
            {
                foreach (string mappedName in mappedNames)
                    assemblyNames.Add(mappedName);
                return;
            }

            assemblyNames.Add(name.Trim());
        }

        private static List<string> GetStoredReferencedAssemblyNames()
        {
            if (!ProjectSettingsHasSetting(AssemblyListSetting))
                return new List<string>();

            using Variant value = ProjectSettingsGetSetting(AssemblyListSetting);
            string[] storedNames = value.VariantType switch
            {
                Variant.Type.PackedStringArray => value.AsStringArray(),
                Variant.Type.Array => GetStringArray(value),
                _ => Array.Empty<string>(),
            };

            return storedNames
                .Where(static name => !string.IsNullOrWhiteSpace(name))
                .Select(static name => name.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        private static string[] GetStringArray(Variant value)
        {
            using var array = value.AsGodotArray();
            return array
                .Select(static item => item.AsString())
                .ToArray();
        }

        private static void UpdateStoredReferencedAssemblyNames(SortedSet<string> loadedScriptAssemblies)
        {
            string[] newAssemblyList = loadedScriptAssemblies.ToArray();
            string[] oldAssemblyList = GetStoredReferencedAssemblyNames().ToArray();
            if (oldAssemblyList.SequenceEqual(newAssemblyList, StringComparer.Ordinal))
                return;

            ProjectSettingsSetSetting(AssemblyListSetting, newAssemblyList);
            NativeFuncs.godotsharp_project_settings_save();
        }

        private static bool ProjectSettingsHasSetting(string settingName)
        {
            using godot_string settingNameNative = Marshaling.ConvertStringToNative(settingName);
            return NativeFuncs.godotsharp_project_settings_has_setting(settingNameNative).ToBool();
        }

        private static Variant ProjectSettingsGetSetting(string settingName)
        {
            using godot_string settingNameNative = Marshaling.ConvertStringToNative(settingName);
            NativeFuncs.godotsharp_project_settings_get_setting(settingNameNative, out godot_variant value);
            return Variant.CreateTakingOwnershipOfDisposableValue(value);
        }

        private static void ProjectSettingsSetSetting(string settingName, Variant value)
        {
            using godot_string settingNameNative = Marshaling.ConvertStringToNative(settingName);
            NativeFuncs.godotsharp_project_settings_set_setting(settingNameNative, (godot_variant)value.NativeVar);
        }

        private static string ProjectSettingsGlobalizePath(string path)
        {
            using godot_string pathNative = Marshaling.ConvertStringToNative(path);
            NativeFuncs.godotsharp_project_settings_globalize_path(pathNative, out godot_string result);
            using (result)
            {
                return Marshaling.ConvertStringToManaged(result);
            }
        }

        private static bool IsIgnoredReferencedAssembly(string assemblyName, string mainAssemblyName)
        {
            return string.IsNullOrEmpty(assemblyName) ||
                assemblyName == mainAssemblyName ||
                assemblyName.StartsWith("System", StringComparison.Ordinal) ||
                assemblyName.StartsWith("Microsoft", StringComparison.Ordinal) ||
                assemblyName.StartsWith("netstandard", StringComparison.Ordinal) ||
                assemblyName == "GodotSharp" ||
                assemblyName == "GodotSharpEditor" ||
                assemblyName == "GodotPlugins";
        }

        // Capture the timestamp at load time. A later external build can replace the file
        // while the editor still uses the old assembly. Never keep the collectible assembly alive.
        private sealed record AssemblyTime(DateTime LastWriteTime);
        private static readonly ConditionalWeakTable<Assembly, AssemblyTime> _assemblyTimes = new();

        private static void RecordAssemblyTime(Assembly assembly, string path)
        {
            if (File.Exists(path))
                _assemblyTimes.GetValue(assembly, _ => new AssemblyTime(File.GetLastWriteTime(path)));
        }

        public static DateTime GetScriptAssemblyTime(string scriptPath)
        {
            return _pathTypeBiMap.TryGetScriptType(scriptPath, out Type? type) &&
                _assemblyTimes.TryGetValue(type.Assembly, out AssemblyTime? time)
                ? time.LastWriteTime : DateTime.MinValue;
        }

        public static string? GetSourceFilePath(string scriptPath)
        {
            _sourceFilePaths.TryGetValue(scriptPath, out string? sourceFile);
            return sourceFile;
        }

        // Called from GodotPlugins
        public static void LookupScriptsInAssembly(Assembly assembly)
        {
            LookupScriptsInAssembly(assembly, null);
        }

        private static void LookupScriptsInAssembly(Assembly assembly, List<Type>? externalScriptTypes)
        {
            static void LookupScriptForClass(Type type, List<Type>? externalTypes)
            {
                var scriptPathAttr = type.GetCustomAttributes(inherit: false)
                    .OfType<ScriptPathAttribute>()
                    .FirstOrDefault();

                if (scriptPathAttr == null)
                    return;

                _pathTypeBiMap.Add(scriptPathAttr.Path, type);

                if (scriptPathAttr.SourceFile != null)
                {
                    _sourceFilePaths.TryAdd(scriptPathAttr.Path, scriptPathAttr.SourceFile);
                }

                if (externalTypes != null)
                {
                    externalTypes.Add(type);
                }

                if (AlcReloadCfg.IsAlcReloadingEnabled)
                {
                    AddTypeForAlcReloading(type);
                }
            }

            var assemblyHasScriptsAttr = assembly.GetCustomAttributes(inherit: false)
                .OfType<AssemblyHasScriptsAttribute>()
                .FirstOrDefault();

            if (assemblyHasScriptsAttr == null)
                return;

            // GetTypes() can throw ReflectionTypeLoadException when an assembly references
            // types from assemblies that aren't loaded. Use partial results in that case.
            IEnumerable<Type> typesToScan;
            if (assemblyHasScriptsAttr.RequiresLookup)
            {
                var typeOfGodotObject = typeof(GodotObject);
                Type[] allTypes;
                try
                {
                    allTypes = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException e)
                {
                    // Use the types that did load successfully.
                    allTypes = e.Types.Where(t => t != null).ToArray()!;
                }
                typesToScan = allTypes.Where(t => !t.IsNested && typeOfGodotObject.IsAssignableFrom(t));
            }
            else
            {
                typesToScan = assemblyHasScriptsAttr.ScriptTypes ?? Enumerable.Empty<Type>();
            }

            foreach (var type in typesToScan)
            {
                try
                {
                    LookupScriptForClass(type, externalScriptTypes);
                }
                catch (TypeLoadException)
                {
                    //if (OS.IsStdOutVerbose())
                    //onsole.Error.WriteLine($"[.NET] Failed to process type '{type}': {e.Message}");
                }
            }

            // This method may be called before initialization.
            if (NativeFuncs.godotsharp_dotnet_module_is_initialized().ToBool() && Engine.IsEditorHint())
            {
                if (_pathTypeBiMap.Paths.Count > 0)
                {
                    Callable.From(() =>
                    {
                        string[] scriptPaths = _pathTypeBiMap.Paths.ToArray();
                        using godot_packed_string_array scriptPathsNative =
                            Marshaling.ConvertSystemArrayToNativePackedStringArray(scriptPaths);
                        NativeFuncs.godotsharp_internal_editor_file_system_update_files(scriptPathsNative);
                    }).CallDeferred();
                }
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void RaiseEventSignal(IntPtr ownerGCHandlePtr,
            godot_string_name* eventSignalName, godot_variant** args, int argCount, godot_bool* outOwnerIsNull)
        {
            try
            {
                var owner = (GodotObject?)GCHandle.FromIntPtr(ownerGCHandlePtr).Target;

                if (owner == null)
                {
                    *outOwnerIsNull = godot_bool.True;
                    return;
                }

                *outOwnerIsNull = godot_bool.False;

                owner.RaiseGodotClassSignalCallbacks(CustomUnsafe.AsRef(eventSignalName),
                    new NativeVariantPtrArgs(args, argCount));
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
                *outOwnerIsNull = godot_bool.False;
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void RaiseEventSignalViaTrampoline(
            RaiseSignalTrampolineDelegate raiseSignalTrampoline,
            IntPtr ownerGCHandlePtr, godot_variant** args, int argCount,
            godot_variant_call_error* refCallError, godot_bool* outOwnerIsNull)
        {
            try
            {
                object? owner = GCHandle.FromIntPtr(ownerGCHandlePtr).Target;

                if (owner == null)
                {
                    *outOwnerIsNull = godot_bool.True;
                    return;
                }

                *outOwnerIsNull = godot_bool.False;

                raiseSignalTrampoline(owner, new NativeVariantPtrArgs(args, argCount), ref *refCallError);
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
                *outOwnerIsNull = godot_bool.False;
            }
        }

        [UnmanagedCallersOnly]
        internal static godot_bool ScriptIsOrInherits(IntPtr scriptPtr, IntPtr scriptPtrMaybeBase)
        {
            try
            {
                if (!_scriptTypeBiMap.TryGetScriptType(scriptPtr, out Type? scriptType))
                    return godot_bool.False;

                if (!_scriptTypeBiMap.TryGetScriptType(scriptPtrMaybeBase, out Type? maybeBaseType))
                    return godot_bool.False;

                return (scriptType == maybeBaseType || maybeBaseType.IsAssignableFrom(scriptType)).ToGodotBool();
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
                return godot_bool.False;
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe godot_bool AddScriptBridge(IntPtr scriptPtr, godot_string* scriptPath)
        {
            try
            {
                string scriptPathStr = Marshaling.ConvertStringToManaged(*scriptPath);
                return AddScriptBridgeCore(scriptPtr, scriptPathStr).ToGodotBool();
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
                return godot_bool.False;
            }
        }

        private static bool AddScriptBridgeCore(IntPtr scriptPtr, string scriptPath)
        {
            _scriptTypeBiMap.ReadWriteLock.EnterUpgradeableReadLock();
            try
            {
                if (!_scriptTypeBiMap.IsScriptRegistered(scriptPtr))
                {
                    if (!_pathTypeBiMap.TryGetScriptType(scriptPath, out Type? scriptType))
                        return false;

                    _scriptTypeBiMap.ReadWriteLock.EnterWriteLock();
                    try
                    {
                        _scriptTypeBiMap.Add(scriptPtr, scriptType);
                    }
                    finally
                    {
                        _scriptTypeBiMap.ReadWriteLock.ExitWriteLock();
                    }
                }
            }
            finally
            {
                _scriptTypeBiMap.ReadWriteLock.ExitUpgradeableReadLock();
            }

            return true;
        }

        [UnmanagedCallersOnly]
        internal static unsafe void GetOrCreateScriptBridgeForPath(godot_string* scriptPath, godot_ref* outScript)
        {
            string scriptPathStr = Marshaling.ConvertStringToManaged(*scriptPath);

            if (!_pathTypeBiMap.TryGetScriptType(scriptPathStr, out Type? scriptType))
            {
                NativeFuncs.godotsharp_internal_new_csharp_script(outScript);
                return;
            }

            Debug.Assert(!scriptType.IsGenericTypeDefinition,
                $"Cannot get or create script for a generic type definition '{scriptType.FullName}'. Path: '{scriptPathStr}'.");

            GetOrCreateScriptBridgeForType(scriptType, outScript);
        }

        private static unsafe void GetOrCreateScriptBridgeForType(Type scriptType, godot_ref* outScript)
        {
            _scriptTypeBiMap.ReadWriteLock.EnterUpgradeableReadLock();
            try
            {
                if (_scriptTypeBiMap.TryGetScriptPtr(scriptType, out IntPtr scriptPtr))
                {
                    // Use existing
                    NativeFuncs.godotsharp_ref_new_from_ref_counted_ptr(out *outScript, scriptPtr);
                    return;
                }

                // This path is slower, but it's only executed for the first instantiation of the type
                CreateScriptBridgeForType(scriptType, outScript);
            }
            finally
            {
                _scriptTypeBiMap.ReadWriteLock.ExitUpgradeableReadLock();
            }

            NativeFuncs.godotsharp_internal_reload_registered_script(outScript->Reference);
        }

        internal static unsafe void GetOrLoadOrCreateScriptForType(Type scriptType, godot_ref* outScript)
        {
            static bool GetPathOtherwiseGetOrCreateScript(Type scriptType, godot_ref* outScript,
                [MaybeNullWhen(false)] out string scriptPath, out bool needsVirtualPath)
            {
                needsVirtualPath = false;
                _scriptTypeBiMap.ReadWriteLock.EnterUpgradeableReadLock();
                try
                {
                    if (_scriptTypeBiMap.TryGetScriptPtr(scriptType, out IntPtr scriptPtr))
                    {
                        // Use existing
                        NativeFuncs.godotsharp_ref_new_from_ref_counted_ptr(out *outScript, scriptPtr);
                        scriptPath = null;
                        return false;
                    }

                    // This path is slower, but it's only executed for the first instantiation of the type

                    if (_pathTypeBiMap.TryGetScriptPath(scriptType, out scriptPath))
                        return true;

                    if (scriptType.IsConstructedGenericType)
                    {
                        // If the script type is generic, also try looking for the path of the generic type definition
                        // since we can use it to create the script.
                        Type genericTypeDefinition = scriptType.GetGenericTypeDefinition();
                        if (_pathTypeBiMap.TryGetGenericTypeDefinitionPath(genericTypeDefinition, out scriptPath))
                        {
                            needsVirtualPath = true;
                            return true;
                        }
                    }

                    CreateScriptBridgeForType(scriptType, outScript);
                    scriptPath = null;
                }
                finally
                {
                    _scriptTypeBiMap.ReadWriteLock.ExitUpgradeableReadLock();
                }

                NativeFuncs.godotsharp_internal_reload_registered_script(outScript->Reference);
                return false;
            }

            static string GetVirtualConstructedGenericTypeScriptPath(Type scriptType, string scriptPath)
            {
                // Constructed generic types all have the same path which is not allowed by Godot
                // (every Resource must have a unique path). So we create a unique "virtual" path
                // for each type.

                if (scriptPath.StartsWith("res://", StringComparison.Ordinal))
                {
                    scriptPath = scriptPath.Substring("res://".Length);
                }
                else if (scriptPath.StartsWith("csharp://", StringComparison.Ordinal))
                {
                    // Already a csharp:// path from an external assembly; strip scheme.
                    scriptPath = scriptPath.Substring("csharp://".Length);
                }
                else
                {
                    throw new ArgumentException(
                        "Script path must start with 'res://' or 'csharp://'.", nameof(scriptPath));
                }

                return $"csharp://{scriptPath}:{scriptType}.cs";
            }

            if (GetPathOtherwiseGetOrCreateScript(scriptType, outScript, out string? scriptPath, out bool needsVirtualPath))
            {
                // This path is slower, but it's only executed for the first instantiation of the type

                if (needsVirtualPath)
                {
                    // If the script type is generic it can't be loaded using the real script path.
                    // Construct a virtual path unique to this constructed generic type and add it
                    // to the path bimap so they can be found later by their virtual path.
                    // IMPORTANT: The virtual path must be added to _pathTypeBiMap before the first
                    // load of the script, otherwise the loaded script won't be added to _scriptTypeBiMap.
                    scriptPath = GetVirtualConstructedGenericTypeScriptPath(scriptType, scriptPath);

                    _scriptTypeBiMap.ReadWriteLock.EnterWriteLock();
                    try
                    {
                        _pathTypeBiMap.Add(scriptPath, scriptType);
                    }
                    finally
                    {
                        _scriptTypeBiMap.ReadWriteLock.ExitWriteLock();
                    }
                }

                // This must be done outside the read-write lock, as the script resource loading can lock it
                using godot_string scriptPathIn = Marshaling.ConvertStringToNative(scriptPath);
                if (!NativeFuncs.godotsharp_internal_script_load(scriptPathIn, outScript).ToBool())
                {
                    GD.PushError($"Cannot load script for type '{scriptType.FullName}'. Path: '{scriptPath}'.");

                    // If loading of the script fails, best we can do create a new script
                    // with no path, as we do for types without an associated script file.
                    GetOrCreateScriptBridgeForType(scriptType, outScript);
                }

                if (scriptType.IsConstructedGenericType)
                {
                    // When reloading generic scripts they won't be added to the script bimap because their
                    // virtual path won't be in the path bimap yet. The current method executes when a derived type
                    // is trying to get or create the script for their base type. The code above has now added
                    // the virtual path to the path bimap and loading the script with that path should retrieve
                    // any existing script, so now we have a chance to make sure it's added to the script bimap.
                    AddScriptBridgeCore(outScript->Reference, scriptPath);
                }
            }
        }

        /// <summary>
        /// WARNING: We need to make sure that after unlocking the bimap, we call godotsharp_internal_reload_registered_script
        /// </summary>
        private static unsafe void CreateScriptBridgeForType(Type scriptType, godot_ref* outScript)
        {
            Debug.Assert(!scriptType.IsGenericTypeDefinition,
                $"Script type must be a constructed generic type or not generic at all. Type: {scriptType}.");

            _scriptTypeBiMap.ReadWriteLock.EnterWriteLock();
            try
            {
                NativeFuncs.godotsharp_internal_new_csharp_script(outScript);
                IntPtr scriptPtr = outScript->Reference;

                _scriptTypeBiMap.Add(scriptPtr, scriptType);
            }
            finally
            {
                _scriptTypeBiMap.ReadWriteLock.ExitWriteLock();
            }
        }

        [UnmanagedCallersOnly]
        internal static void RemoveScriptBridge(IntPtr scriptPtr)
        {
            _scriptTypeBiMap.ReadWriteLock.EnterWriteLock();
            try
            {
                _scriptTypeBiMap.Remove(scriptPtr);
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
            }
            finally
            {
                _scriptTypeBiMap.ReadWriteLock.ExitWriteLock();
            }
        }

        [UnmanagedCallersOnly]
        internal static godot_bool TryReloadRegisteredScriptWithClass(IntPtr scriptPtr)
        {
            _scriptTypeBiMap.ReadWriteLock.EnterUpgradeableReadLock();
            try
            {
                if (_scriptTypeBiMap.TryGetScriptType(scriptPtr, out _))
                {
                    // NOTE:
                    // Currently, we reload all scripts, not only the ones from the unloaded ALC.
                    // As such, we need to handle this case instead of treating it as an error.
                    NativeFuncs.godotsharp_internal_reload_registered_script(scriptPtr);
                    return godot_bool.True;
                }

                if (!_scriptDataForReload.TryGetValue(scriptPtr, out var dataForReload))
                {
                    GD.PushError("Missing class qualified name for reloading script");
                    return godot_bool.False;
                }

                _ = _scriptDataForReload.TryRemove(scriptPtr, out _);

                if (dataForReload.assemblyName == null)
                {
                    GD.PushError(
                        $"Missing assembly name of class '{dataForReload.classFullName}' for reloading script");
                    return godot_bool.False;
                }

                var scriptType = ReflectionUtils.FindTypeInLoadedAssemblies(dataForReload.assemblyName,
                    dataForReload.classFullName);

                if (scriptType == null)
                {
                    // The class was removed, can't reload
                    return godot_bool.False;
                }

                if (!typeof(GodotObject).IsAssignableFrom(scriptType))
                {
                    // The class no longer inherits GodotObject, can't reload
                    return godot_bool.False;
                }

                _scriptTypeBiMap.ReadWriteLock.EnterWriteLock();
                try
                {
                    _scriptTypeBiMap.Add(scriptPtr, scriptType);
                }
                finally
                {
                    _scriptTypeBiMap.ReadWriteLock.ExitWriteLock();
                }

                NativeFuncs.godotsharp_internal_reload_registered_script(scriptPtr);

                return godot_bool.True;
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
                return godot_bool.False;
            }
            finally
            {
                _scriptTypeBiMap.ReadWriteLock.ExitUpgradeableReadLock();
            }
        }

        private static unsafe void GetScriptTypeInfo(Type scriptType, godot_csharp_type_info* outTypeInfo)
        {
            godot_string className = Marshaling.ConvertStringToNative(ReflectionUtils.ConstructTypeName(scriptType));

            StringName? nativeBase = GodotObject.InternalGetClassNativeBaseName(scriptType);

            godot_string_name nativeBaseName = nativeBase != null
                ? NativeFuncs.godotsharp_string_name_new_copy((godot_string_name)nativeBase.NativeValue)
                : default;

            bool isTool = scriptType.IsDefined(typeof(ToolAttribute), inherit: false);

            // If the type is nested and the parent type is a tool script,
            // consider the nested type a tool script as well.
            if (!isTool && scriptType.IsNested)
            {
                isTool = scriptType.DeclaringType?.IsDefined(typeof(ToolAttribute), inherit: false) ?? false;
            }

            // Every script in the GodotTools assembly is a tool script.
            if (!isTool && scriptType.Assembly.GetName().Name == "GodotTools")
            {
                isTool = true;
            }

            bool isGlobalClass = scriptType.IsDefined(typeof(GlobalClassAttribute), inherit: false);

            var iconAttr = scriptType.GetCustomAttributes(inherit: false)
                .OfType<IconAttribute>()
                .FirstOrDefault();

            godot_string iconPath = Marshaling.ConvertStringToNative(iconAttr?.Path);

            outTypeInfo->ClassName = className;
            outTypeInfo->NativeBaseName = nativeBaseName;
            outTypeInfo->IconPath = iconPath;
            outTypeInfo->IsTool = isTool.ToGodotBool();
            outTypeInfo->IsGlobalClass = isGlobalClass.ToGodotBool();
            outTypeInfo->IsAbstract = scriptType.IsAbstract.ToGodotBool();
            outTypeInfo->IsGenericTypeDefinition = scriptType.IsGenericTypeDefinition.ToGodotBool();
            outTypeInfo->IsConstructedGenericType = scriptType.IsConstructedGenericType.ToGodotBool();
        }

        [ThreadStatic] private static TrampolineCollectorPool? _cachedTrampolineCollectorPool;

        [UnmanagedCallersOnly]
        internal static unsafe void UpdateScriptTrampolines(
            IntPtr scriptPtr, godot_bool* outShouldFallbackToLegacyTrampolines,
            TryAddMethodTrampolineDelegate tryAddMethodTrampoline,
            TryAddPropertyTrampolineDelegate tryAddPropertyTrampoline,
            TryAddRaiseSignalTrampolineDelegate tryAddRaiseSignalTrampoline)
        {
            try
            {
                var scriptType = _scriptTypeBiMap.GetScriptType(scriptPtr);
                Debug.Assert(!scriptType.IsGenericTypeDefinition,
                    $"Script type must be a constructed generic type or not generic at all. Type: {scriptType}.");

                TrampolineCollectorPool collectorPool;

                if (_cachedTrampolineCollectorPool == null)
                {
                    _cachedTrampolineCollectorPool = new(
                        twoArgumentArray: new object[2],
                        collectors: new(
                            new(scriptPtr, tryAddMethodTrampoline),
                            new(scriptPtr, tryAddPropertyTrampoline),
                            new(scriptPtr, tryAddRaiseSignalTrampoline)),
                        collectionOptions: new(includeAncestors: true));

                    collectorPool = _cachedTrampolineCollectorPool.Value;
                }
                else
                {
                    collectorPool = _cachedTrampolineCollectorPool.Value;
                    collectorPool.Collectors.UpdateCollectors(scriptPtr, tryAddMethodTrampoline,
                        tryAddPropertyTrampoline, tryAddRaiseSignalTrampoline);
                }

                GetGodotClassTrampolinesForType(scriptType, collectorPool);

                Type native = GodotObject.InternalGetClassNativeBase(scriptType);

                // No need to check for "HasGodotClassMethod" nor "HasGodotClassSignal",
                // as these always accompany "InvokeGodotClassMethod" and "RaiseGodotClassSignalCallbacks".
                *outShouldFallbackToLegacyTrampolines =
                    (DoesUserScriptContainMethod("InvokeGodotClassMethod")
                     || DoesUserScriptContainMethod("SetGodotClassPropertyValue")
                     || DoesUserScriptContainMethod("GetGodotClassPropertyValue")
                     || DoesUserScriptContainMethod("RaiseGodotClassSignalCallbacks")).ToGodotBool();

                return;

                bool DoesUserScriptContainMethod(string methodName)
                {
                    var methodInfo = scriptType.GetMethod(methodName,
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

                    if (methodInfo == null)
                        return false;

                    for (Type? top = scriptType; top != null && top != native; top = top.BaseType)
                    {
                        if (methodInfo.DeclaringType == top)
                            return true;
                    }

                    return false;
                }
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void UpdateScriptClassInfo(IntPtr scriptPtr, godot_csharp_type_info* outTypeInfo,
            godot_array* outMethodsDest, godot_dictionary* outRpcFunctionsDest, godot_dictionary* outEventSignalsDest,
            godot_ref* outBaseScript)
        {
            try
            {
                // Performance is not critical here as this will be replaced with source generators.
                var scriptType = _scriptTypeBiMap.GetScriptType(scriptPtr);
                Debug.Assert(!scriptType.IsGenericTypeDefinition,
                    $"Script type must be a constructed generic type or not generic at all. Type: {scriptType}.");

                GetScriptTypeInfo(scriptType, outTypeInfo);

                Type native = GodotObject.InternalGetClassNativeBase(scriptType);

                // Methods

                // Performance is not critical here as this will be replaced with source generators.
                using var methods = new Collections.Array();

                if (scriptType != native)
                {
                    var methodList = GetMethodListForType(scriptType);

                    if (methodList != null)
                    {
                        foreach (var method in methodList)
                        {
                            var methodInfo = new Collections.Dictionary();

                            methodInfo.Add("name", method.Name);

                            var returnVal = new Collections.Dictionary()
                            {
                                { "name", method.ReturnVal.Name },
                                { "type", (int)method.ReturnVal.Type },
                                { "usage", (int)method.ReturnVal.Usage }
                            };
                            if (method.ReturnVal.ClassName != null)
                            {
                                returnVal["class_name"] = method.ReturnVal.ClassName;
                            }

                            methodInfo.Add("return_val", returnVal);

                            var methodParams = new Collections.Array();

                            if (method.Arguments != null)
                            {
                                foreach (var param in method.Arguments)
                                {
                                    var pinfo = new Collections.Dictionary()
                                    {
                                        { "name", param.Name },
                                        { "type", (int)param.Type },
                                        { "usage", (int)param.Usage }
                                    };
                                    if (param.ClassName != null)
                                    {
                                        pinfo["class_name"] = param.ClassName;
                                    }

                                    methodParams.Add(pinfo);
                                }
                            }

                            methodInfo.Add("params", methodParams);

                            methodInfo.Add("flags", (int)method.Flags);

                            methods.Add(methodInfo);
                        }
                    }
                }

                *outMethodsDest = NativeFuncs.godotsharp_array_new_copy(
                    (godot_array)methods.NativeValue);

                // RPC functions

                Collections.Dictionary rpcFunctions = new();

                Type? top = scriptType;

                while (top != null && top != native)
                {
                    foreach (var method in top.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance |
                                                          BindingFlags.NonPublic | BindingFlags.Public))
                    {
                        if (method.IsStatic)
                            continue;

                        string methodName = method.Name;

                        if (rpcFunctions.ContainsKey(methodName))
                            continue;

                        var rpcAttr = method.GetCustomAttributes(inherit: false)
                            .OfType<RpcAttribute>().FirstOrDefault();

                        if (rpcAttr == null)
                            continue;

                        var rpcConfig = new Collections.Dictionary();

                        rpcConfig["rpc_mode"] = (long)rpcAttr.Mode;
                        rpcConfig["call_local"] = rpcAttr.CallLocal;
                        rpcConfig["transfer_mode"] = (long)rpcAttr.TransferMode;
                        rpcConfig["channel"] = rpcAttr.TransferChannel;

                        rpcFunctions.Add(methodName, rpcConfig);
                    }

                    top = top.BaseType;
                }

                *outRpcFunctionsDest = NativeFuncs.godotsharp_dictionary_new_copy(
                    (godot_dictionary)rpcFunctions.NativeValue);

                // Event signals

                // Performance is not critical here as this will be replaced with source generators.
                using var signals = new Collections.Dictionary();

                if (scriptType != native)
                {
                    var signalList = GetSignalListForType(scriptType);

                    if (signalList != null)
                    {
                        foreach (var signal in signalList)
                        {
                            string signalName = signal.Name;

                            if (signals.ContainsKey(signalName))
                                continue;

                            var signalParams = new Collections.Array();

                            if (signal.Arguments != null)
                            {
                                foreach (var param in signal.Arguments)
                                {
                                    var pinfo = new Collections.Dictionary()
                                    {
                                        { "name", param.Name },
                                        { "type", (int)param.Type },
                                        { "usage", (int)param.Usage }
                                    };
                                    if (param.ClassName != null)
                                    {
                                        pinfo["class_name"] = param.ClassName;
                                    }

                                    signalParams.Add(pinfo);
                                }
                            }

                            signals.Add(signalName, signalParams);
                        }
                    }
                }

                *outEventSignalsDest = NativeFuncs.godotsharp_dictionary_new_copy(
                    (godot_dictionary)signals.NativeValue);

                // Base script

                var baseType = scriptType.BaseType;
                if (baseType != null && baseType != native)
                {
                    GetOrLoadOrCreateScriptForType(baseType, outBaseScript);
                }
                else
                {
                    *outBaseScript = default;
                }
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
                *outTypeInfo = default;
                *outMethodsDest = NativeFuncs.godotsharp_array_new();
                *outRpcFunctionsDest = NativeFuncs.godotsharp_dictionary_new();
                *outEventSignalsDest = NativeFuncs.godotsharp_dictionary_new();
                *outBaseScript = default;
            }
        }

        private static List<MethodInfo>? GetSignalListForType(Type type)
        {
            var getGodotSignalListMethod = type.GetMethod(
                "GetGodotSignalList",
                BindingFlags.DeclaredOnly | BindingFlags.Static |
                BindingFlags.NonPublic | BindingFlags.Public);

            if (getGodotSignalListMethod == null)
                return null;

            return (List<MethodInfo>?)getGodotSignalListMethod.Invoke(null, null);
        }

        private static List<MethodInfo>? GetMethodListForType(Type type)
        {
            var getGodotMethodListMethod = type.GetMethod(
                "GetGodotMethodList",
                BindingFlags.DeclaredOnly | BindingFlags.Static |
                BindingFlags.NonPublic | BindingFlags.Public);

            if (getGodotMethodListMethod == null)
                return null;

            return (List<MethodInfo>?)getGodotMethodListMethod.Invoke(null, null);
        }

        /// <summary>
        /// This is used as a pool to avoid having to allocate multiple instances of the
        /// collectors and argument arrays when updating trampolines for a script.
        /// </summary>
        private readonly struct TrampolineCollectorPool(
            object[] twoArgumentArray,
            TrampolineCollectors collectors,
            TrampolineCollectionOptions collectionOptions)
        {
            public object[] TwoArgumentArray { get; } = twoArgumentArray;
            public TrampolineCollectors Collectors { get; } = collectors;
            public TrampolineCollectionOptions CollectionOptions { get; } = collectionOptions;
        }

        private static void GetGodotClassTrampolinesForType(Type type, TrampolineCollectorPool collectorPool)
        {
            Type? godotInternalType;

            if (type.IsGenericType)
            {
                var getGodotClassGodotInternalType = type.GetMethod("GetGodotClassGodotInternalType",
                    BindingFlags.DeclaredOnly | BindingFlags.Static |
                    BindingFlags.NonPublic | BindingFlags.Public);

                if (getGodotClassGodotInternalType == null)
                    return;

                godotInternalType = (Type?)getGodotClassGodotInternalType.Invoke(null, null);
            }
            else
            {
                godotInternalType = type.GetNestedType("GodotInternal",
                    BindingFlags.DeclaredOnly | BindingFlags.Static |
                    BindingFlags.NonPublic | BindingFlags.Public);
            }

            if (godotInternalType == null)
                return;

            var getGodotClassTrampolines = godotInternalType.GetMethod(
                "GetGodotClassTrampolines",
                BindingFlags.DeclaredOnly | BindingFlags.Static |
                BindingFlags.NonPublic | BindingFlags.Public);

            if (getGodotClassTrampolines == null)
                return;

            collectorPool.TwoArgumentArray[0] = collectorPool.Collectors;
            collectorPool.TwoArgumentArray[1] = collectorPool.CollectionOptions;
            getGodotClassTrampolines.Invoke(null, collectorPool.TwoArgumentArray);
        }

#pragma warning disable IDE1006 // Naming rule violation
        // ReSharper disable once InconsistentNaming
        // ReSharper disable once NotAccessedField.Local
        [StructLayout(LayoutKind.Sequential)]
        private ref struct godotsharp_property_info
        {
            // Careful with padding...
            public godot_string_name Name; // Not owned
            public godot_string HintString;
            public int Type;
            public int Hint;
            public int Usage;
            public unsafe godot_string_name* ClassName; // Not owned
            public godot_bool Exported;

            public void Dispose()
            {
                HintString.Dispose();
            }
        }
#pragma warning restore IDE1006

        [UnmanagedCallersOnly]
        internal static unsafe void GetPropertyInfoList(IntPtr scriptPtr,
            delegate* unmanaged<IntPtr, godot_string*, void*, int, void> addPropInfoFunc)
        {
            try
            {
                Type scriptType = _scriptTypeBiMap.GetScriptType(scriptPtr);
                GetPropertyInfoListForType(scriptType, scriptPtr, addPropInfoFunc);
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
            }
        }

        private static unsafe void GetPropertyInfoListForType(Type type, IntPtr scriptPtr,
            delegate* unmanaged<IntPtr, godot_string*, void*, int, void> addPropInfoFunc)
        {
            try
            {
                var getGodotPropertyListMethod = type.GetMethod(
                    "GetGodotPropertyList",
                    BindingFlags.DeclaredOnly | BindingFlags.Static |
                    BindingFlags.NonPublic | BindingFlags.Public);

                if (getGodotPropertyListMethod == null)
                    return;

                var properties = (List<PropertyInfo>?)
                    getGodotPropertyListMethod.Invoke(null, null);

                if (properties == null || properties.Count <= 0)
                    return;

                int length = properties.Count;

                // There's no recursion here, so it's ok to go with a big enough number for most cases
                // StackMaxSize = StackMaxLength * sizeof(godotsharp_property_info)
                const int StackMaxLength = 32;
                bool useStack = length < StackMaxLength;

                godotsharp_property_info* interopProperties;

                if (useStack)
                {
                    // Weird limitation, hence the need for aux:
                    // "In the case of pointer types, you can use a stackalloc expression only in a local variable declaration to initialize the variable."
                    var aux = stackalloc godotsharp_property_info[StackMaxLength];
                    interopProperties = aux;
                }
                else
                {
                    interopProperties = ((godotsharp_property_info*)NativeMemory.Alloc(
                        (nuint)length, (nuint)sizeof(godotsharp_property_info)))!;
                }

                try
                {
                    for (int i = 0; i < length; i++)
                    {
                        var property = properties[i];

                        godotsharp_property_info interopProperty = new()
                        {
                            Type = (int)property.Type,
                            Name = (godot_string_name)property.Name.NativeValue, // Not owned
                            Hint = (int)property.Hint,
                            HintString = Marshaling.ConvertStringToNative(property.HintString),
                            Usage = (int)property.Usage,
                            ClassName = property.ClassName is not null
                                ? property.ClassName.NativeValue.DangerousSelfRef.GetUnsafeAddress() // Not owned
                                : null,
                            Exported = property.Exported.ToGodotBool(),
                        };

                        interopProperties[i] = interopProperty;
                    }

                    using godot_string currentClassName =
                        Marshaling.ConvertStringToNative(ReflectionUtils.ConstructTypeName(type));

                    addPropInfoFunc(scriptPtr, &currentClassName, interopProperties, length);

                    // We're borrowing the native value of the StringName entries.
                    // The dictionary needs to be kept alive until `addPropInfoFunc` returns.
                    GC.KeepAlive(properties);
                }
                finally
                {
                    for (int i = 0; i < length; i++)
                        interopProperties[i].Dispose();

                    if (!useStack)
                        NativeMemory.Free(interopProperties);
                }
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
            }
        }

#pragma warning disable IDE1006 // Naming rule violation
        // ReSharper disable once InconsistentNaming
        // ReSharper disable once NotAccessedField.Local
        [StructLayout(LayoutKind.Sequential)]
        private ref struct godotsharp_property_def_val_pair
        {
            // Careful with padding...
            public godot_string_name Name; // Not owned
            public godot_variant Value; // Not owned
        }
#pragma warning restore IDE1006

        private delegate bool InvokeGodotClassStaticMethodDelegate(in godot_string_name method,
            NativeVariantPtrArgs args, out godot_variant ret);

        [UnmanagedCallersOnly]
        internal static unsafe godot_bool CallStatic(IntPtr scriptPtr, godot_string_name* method,
            godot_variant** args, int argCount, godot_variant_call_error* refCallError, godot_variant* outRet)
        {
            try
            {
                Type scriptType = _scriptTypeBiMap.GetScriptType(scriptPtr);

                Type? top = scriptType;
                Type native = GodotObject.InternalGetClassNativeBase(top);

                while (top != null && top != native)
                {
                    var invokeGodotClassStaticMethod = top.GetMethod(
                        "InvokeGodotClassStaticMethod",
                        BindingFlags.DeclaredOnly | BindingFlags.Static |
                        BindingFlags.NonPublic | BindingFlags.Public);

                    if (invokeGodotClassStaticMethod != null)
                    {
                        var invoked =
                            invokeGodotClassStaticMethod.CreateDelegate<InvokeGodotClassStaticMethodDelegate>()(
                                CustomUnsafe.AsRef(method), new NativeVariantPtrArgs(args, argCount),
                                out godot_variant retValue);
                        if (invoked)
                        {
                            *outRet = retValue;
                            return godot_bool.True;
                        }
                    }

                    top = top.BaseType;
                }
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
                *outRet = default;
                return godot_bool.False;
            }

            *outRet = default;
            (*refCallError).Error = godot_variant_call_error_error.GODOT_CALL_ERROR_CALL_ERROR_INVALID_METHOD;
            return godot_bool.False;
        }

        [UnmanagedCallersOnly]
        internal static unsafe godot_bool CallStaticWithTrampoline(MethodTrampolineDelegate methodTrampoline,
            godot_variant** args, int argCount, godot_variant_call_error* refCallError, godot_variant* outRet)
        {
            try
            {
                *outRet = methodTrampoline(null, new NativeVariantPtrArgs(args, argCount), ref *refCallError);
                return godot_bool.True;
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
                *outRet = default;
                return godot_bool.False;
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void GetPropertyDefaultValues(IntPtr scriptPtr,
            delegate* unmanaged<IntPtr, void*, int, void> addDefValFunc)
        {
            try
            {
                Type? top = _scriptTypeBiMap.GetScriptType(scriptPtr);
                Type native = GodotObject.InternalGetClassNativeBase(top);

                while (top != null && top != native)
                {
                    GetPropertyDefaultValuesForType(top, scriptPtr, addDefValFunc);

                    top = top.BaseType;
                }
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
            }
        }

        [SkipLocalsInit]
        private static unsafe void GetPropertyDefaultValuesForType(Type type, IntPtr scriptPtr,
            delegate* unmanaged<IntPtr, void*, int, void> addDefValFunc)
        {
            try
            {
                var getGodotPropertyDefaultValuesMethod = type.GetMethod(
                    "GetGodotPropertyDefaultValues",
                    BindingFlags.DeclaredOnly | BindingFlags.Static |
                    BindingFlags.NonPublic | BindingFlags.Public);

                if (getGodotPropertyDefaultValuesMethod == null)
                    return;

                var defaultValuesObj = getGodotPropertyDefaultValuesMethod.Invoke(null, null);

                if (defaultValuesObj == null)
                    return;

                Dictionary<StringName, Variant> defaultValues;

                if (defaultValuesObj is Dictionary<StringName, object> defaultValuesLegacy)
                {
                    // We have to support this for some time, otherwise this could cause data loss for projects
                    // built with previous releases. Ideally, we should remove this before Godot 4.0 stable.

                    if (defaultValuesLegacy.Count <= 0)
                        return;

                    defaultValues = new();

                    foreach (var pair in defaultValuesLegacy)
                    {
                        defaultValues[pair.Key] = Variant.CreateTakingOwnershipOfDisposableValue(
                            DelegateUtils.RuntimeTypeConversionHelper.ConvertToVariant(pair.Value));
                    }
                }
                else
                {
                    defaultValues = (Dictionary<StringName, Variant>)defaultValuesObj;
                }

                if (defaultValues.Count <= 0)
                    return;

                int length = defaultValues.Count;

                // There's no recursion here, so it's ok to go with a big enough number for most cases
                // StackMaxSize = StackMaxLength * sizeof(godotsharp_property_def_val_pair)
                const int StackMaxLength = 32;
                bool useStack = length < StackMaxLength;

                godotsharp_property_def_val_pair* interopDefaultValues;

                if (useStack)
                {
                    // Weird limitation, hence the need for aux:
                    // "In the case of pointer types, you can use a stackalloc expression only in a local variable declaration to initialize the variable."
                    var aux = stackalloc godotsharp_property_def_val_pair[StackMaxLength];
                    interopDefaultValues = aux;
                }
                else
                {
                    interopDefaultValues = ((godotsharp_property_def_val_pair*)NativeMemory.Alloc(
                        (nuint)length, (nuint)sizeof(godotsharp_property_def_val_pair)))!;
                }

                try
                {
                    int i = 0;
                    foreach (var defaultValuePair in defaultValues)
                    {
                        godotsharp_property_def_val_pair interopProperty = new()
                        {
                            Name = (godot_string_name)defaultValuePair.Key.NativeValue, // Not owned
                            Value = (godot_variant)defaultValuePair.Value.NativeVar // Not owned
                        };

                        interopDefaultValues[i] = interopProperty;

                        i++;
                    }

                    addDefValFunc(scriptPtr, interopDefaultValues, length);

                    // We're borrowing the native value of the StringName and Variant entries.
                    // The dictionary needs to be kept alive until `addDefValFunc` returns.
                    GC.KeepAlive(defaultValues);
                }
                finally
                {
                    if (!useStack)
                        NativeMemory.Free(interopDefaultValues);
                }
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe godot_bool SwapGCHandleForType(IntPtr oldGCHandlePtr, IntPtr* outNewGCHandlePtr,
            godot_bool createWeak)
        {
            try
            {
                var oldGCHandle = GCHandle.FromIntPtr(oldGCHandlePtr);

                object? target = oldGCHandle.Target;

                if (target == null)
                {
                    CustomGCHandle.Free(oldGCHandle);
                    *outNewGCHandlePtr = IntPtr.Zero;
                    return godot_bool.False; // Called after the managed side was collected, so nothing to do here
                }

                // Release the current weak handle and replace it with a strong handle.
                var newGCHandle = createWeak.ToBool()
                    ? CustomGCHandle.AllocWeak(target)
                    : CustomGCHandle.AllocStrong(target);

                CustomGCHandle.Free(oldGCHandle);
                *outNewGCHandlePtr = GCHandle.ToIntPtr(newGCHandle);
                return godot_bool.True;
            }
            catch (Exception e)
            {
                ExceptionUtils.LogException(e);
                *outNewGCHandlePtr = IntPtr.Zero;
                return godot_bool.False;
            }
        }
    }
}
