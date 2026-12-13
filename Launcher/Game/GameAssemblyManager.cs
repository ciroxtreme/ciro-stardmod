using Android.App;
using MonoGame.Framework.Utilities;
using Launcher.Game;
using Launcher.UI;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using Mono.Cecil;
using Xamarin.Android.AssemblyStore;

namespace Launcher;

internal class GameAssemblyManager
{
    public const string AssembliesDirName = "Stardew Assemblies";
    public static string AssembliesDirPath => Path.Combine(FileTool.ExternalFilesDir, AssembliesDirName);
    public const string StardewDllName = "StardewValley.dll";
    public const string MonoGameDLLFileName = "MonoGame.Framework.dll";
    public static string StardewValleyFilePath => Path.Combine(AssembliesDirPath, StardewDllName);
    public static void VerifyAssemblies()
    {
        Console.WriteLine("Verify Assemblies");
        var assembliesOutputDirPath = AssembliesDirPath;
        if (Directory.Exists(assembliesOutputDirPath))
            Directory.Delete(assembliesOutputDirPath, true);
        FileTool.MakeSureDirectory(assembliesOutputDirPath);

        {
            Console.WriteLine("try clone stardew assemblies");
            //clone dlls Stardew Valley - try base APK first, then arm64 split APK for .NET 9+
            var store = new AssemblyStoreExplorer(GameApkTool.BaseApkPath, keepStoreInMemory: true);
            if (store.Assemblies.Count == 0 && GameApkTool.Arm64ApkPath != null)
            {
                Console.WriteLine("No assemblies in base APK, trying arm64 split APK");
                store = new AssemblyStoreExplorer(GameApkTool.Arm64ApkPath, keepStoreInMemory: true);
            }
            foreach (var asm in store.Assemblies)
            {
                asm.ExtractImage(assembliesOutputDirPath);
            }
            Console.WriteLine("done clone stardew assemblies");
        }

        {
            Console.WriteLine("try clone SMAPI Game Loader Assemblies");
            //clone dll & no trimming from this app 
            var appInfo = Application.Context.ApplicationInfo;
            var store = new AssemblyStoreExplorer(appInfo.PublicSourceDir, keepStoreInMemory: true);
            foreach (var asm in store.Assemblies)
            {
                asm.ExtractImage(assembliesOutputDirPath);
            }
            Console.WriteLine("done clone SMAPI Game Loader Assemblies");
        }

        var debugLogPath = Path.Combine(FileTool.ExternalFilesDir, "publicize_debug.log");
        var monoFiles = Directory.GetFiles(assembliesOutputDirPath, "*MonoGame*.dll");
        File.WriteAllText(debugLogPath, $"MonoGame files: {string.Join(", ", monoFiles)}\n");

        PublicizeAssembly(StardewValleyFilePath, "StardewValley.Menus.MobileFarmChooser", publicizeFields: true, publicizeMethods: true, debugLogPath: debugLogPath);
        PublicizeAssembly(Path.Combine(AssembliesDirPath, MonoGameDLLFileName), "Microsoft.Xna.Framework.Game", publicizeFields: false, publicizeMethods: true, methodNameFilter: new[] { "Update", "Draw" }, debugLogPath: debugLogPath);
    }

    static void PublicizeAssembly(string dllPath, string targetTypeName, bool publicizeFields, bool publicizeMethods, string[]? methodNameFilter = null, string? debugLogPath = null)
    {
        if (!File.Exists(dllPath))
        {
            if (debugLogPath != null)
                File.AppendAllText(debugLogPath, $"MISSING: {dllPath}\n");
            ErrorDialogTool.Show(new FileNotFoundException("DLL not found", dllPath), $"Missing {Path.GetFileName(dllPath)}");
            return;
        }

        Console.WriteLine($"Publicizing {Path.GetFileName(dllPath)} ({targetTypeName})");
        var tempPath = dllPath + ".public.tmp";
        try
        {
            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(AssembliesDirPath);
            var readerParams = new ReaderParameters
            {
                AssemblyResolver = resolver,
                ReadWrite = false
            };

            bool foundType = false;
            using (var asm = AssemblyDefinition.ReadAssembly(dllPath, readerParams))
            {
                foreach (var module in asm.Modules)
                {
                    var targetType = module.GetType(targetTypeName);
                    if (targetType != null)
                    {
                        foundType = true;
                        PublicizeType(targetType, publicizeFields, publicizeMethods, methodNameFilter);
                    }
                }
                asm.Write(tempPath);
            }
            File.Move(tempPath, dllPath, overwrite: true);

            // Verify by re-reading
            using (var verifyAsm = AssemblyDefinition.ReadAssembly(dllPath, new ReaderParameters { ReadWrite = false }))
            {
                var vt = verifyAsm.MainModule.GetType(targetTypeName);
                var updateMethod = vt?.Methods.FirstOrDefault(m => m.Name == "Update");
                var msg = $"Publicized {dllPath} | foundType={foundType} | Update.IsPublic={updateMethod?.IsPublic}\n";
                Console.WriteLine(msg);
                if (debugLogPath != null)
                    File.AppendAllText(debugLogPath, msg);
                if (!foundType || (methodNameFilter != null && updateMethod != null && !updateMethod.IsPublic))
                    ErrorDialogTool.Show(new Exception(msg), "Publicize verification failed");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error publicizing {Path.GetFileName(dllPath)}: {ex}");
            ErrorDialogTool.Show(ex, $"Error publicizing {Path.GetFileName(dllPath)}");
        }
    }

    static void PublicizeType(TypeDefinition type, bool publicizeFields, bool publicizeMethods, string[]? methodNameFilter)
    {
        if (type.IsNested)
        {
            if (!type.IsNestedPublic)
                type.IsNestedPublic = true;
        }
        else if (!type.IsPublic)
        {
            type.IsPublic = true;
        }

        if (publicizeFields)
        {
            foreach (var field in type.Fields)
            {
                if (!field.IsPublic)
                    field.IsPublic = true;
            }
        }

        if (publicizeMethods)
        {
            foreach (var method in type.Methods)
            {
                if (methodNameFilter != null && !methodNameFilter.Contains(method.Name))
                    continue;
                if (!method.IsPublic)
                    method.IsPublic = true;
            }
        }

        foreach (var nested in type.NestedTypes)
            PublicizeType(nested, publicizeFields, publicizeMethods, methodNameFilter);
    }
    public static Assembly LoadAssembly(string dllFileName)
    {
        return Assembly.LoadFrom(Path.Combine(AssembliesDirPath, dllFileName));
    }

    static string LibDirPath => Path.Combine(FileTool.ExternalFilesDir, "lib");
    internal static void VerifyLibs()
    {
        Console.WriteLine("try setup libs");
        //clean lib first
        Console.WriteLine("clean up lib dir");
        if (Directory.Exists(LibDirPath))
            Directory.Delete(LibDirPath, true);
        Console.WriteLine("done setup libs");
    }
}
