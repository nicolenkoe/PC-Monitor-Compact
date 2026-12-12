using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Mono.Cecil;
using Mono.Cecil.Cil;

static class Build
{
    static int Main(string[] args)
    {
        try { Patch(args); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    static void Patch(string[] args)
    {
        using (var original = AssemblyDefinition.ReadAssembly(args[0]))
        using (var donor = AssemblyDefinition.ReadAssembly(args[1]))
        {
            var module = original.MainModule;
            bool translator = args.Length == 4;
            var source = donor.MainModule.GetType(translator ? "TranslatorBootstrap" : "StartupMenu");
            var target = new TypeDefinition("", source.Name, source.Attributes,
                module.TypeSystem.Object);
            module.Types.Add(target);
            var methods = new Dictionary<string, MethodDefinition>();
            foreach (var method in source.Methods)
            {
                var copy = new MethodDefinition(method.Name, method.Attributes,
                    module.ImportReference(method.ReturnType));
                copy.ImplAttributes = method.ImplAttributes;
                foreach (var parameter in method.Parameters)
                    copy.Parameters.Add(new ParameterDefinition(parameter.Name,
                        parameter.Attributes, module.ImportReference(parameter.ParameterType)));
                target.Methods.Add(copy);
                methods.Add(method.Name, copy);
            }

            foreach (var method in source.Methods)
            {
                var copy = methods[method.Name];
                if (method.IsPInvokeImpl)
                {
                    var import = method.PInvokeInfo;
                    var library = module.ModuleReferences.FirstOrDefault(item => item.Name == import.Module.Name);
                    if (library == null)
                    {
                        library = new ModuleReference(import.Module.Name);
                        module.ModuleReferences.Add(library);
                    }
                    copy.PInvokeInfo = new PInvokeInfo(import.Attributes, import.EntryPoint, library);
                    continue;
                }
                copy.Body.InitLocals = method.Body.InitLocals;
                var variables = new Dictionary<VariableDefinition, VariableDefinition>();
                foreach (var local in method.Body.Variables)
                {
                    var variable = new VariableDefinition(module.ImportReference(local.VariableType));
                    variables.Add(local, variable);
                    copy.Body.Variables.Add(variable);
                }

                foreach (var instruction in method.Body.Instructions)
                {
                    var called = instruction.Operand as MethodReference;
                    var field = instruction.Operand as FieldReference;
                    var type = instruction.Operand as TypeReference;
                    var local = instruction.Operand as VariableDefinition;
                    var parameter = instruction.Operand as ParameterDefinition;
                    if (called != null)
                        instruction.Operand = called.DeclaringType == source
                            ? methods[called.Name] : module.ImportReference(called);
                    else if (field != null)
                        instruction.Operand = module.ImportReference(field);
                    else if (type != null)
                        instruction.Operand = module.ImportReference(type);
                    else if (local != null)
                        instruction.Operand = variables[local];
                    else if (parameter != null)
                        instruction.Operand = copy.Parameters[parameter.Index];
                    copy.Body.Instructions.Add(instruction);
                }

                foreach (var handler in method.Body.ExceptionHandlers)
                {
                    if (handler.CatchType != null)
                        handler.CatchType = module.ImportReference(handler.CatchType);
                    copy.Body.ExceptionHandlers.Add(handler);
                }
            }

            var constructor = module.GetType("MonitorWindow").Methods.Single(m => m.Name == ".ctor");
            var end = constructor.Body.Instructions.Last();
            var il = constructor.Body.GetILProcessor();
            if (translator)
            {
                var start = module.EntryPoint.Body.GetILProcessor();
                start.InsertBefore(module.EntryPoint.Body.Instructions[0],
                    start.Create(OpCodes.Call, methods["InitializeWidgetDpi"]));
                module.Resources.Add(new EmbeddedResource("ScreenTranslator.dll",
                    ManifestResourceAttributes.Private, File.ReadAllBytes(args[3])));
                il.InsertBefore(end, il.Create(OpCodes.Ldarg_0));
            }
            else il.InsertBefore(end, il.Create(OpCodes.Ldloc, constructor.Body.Variables[1]));
            il.InsertBefore(end, il.Create(OpCodes.Call, methods["Install"]));
            const string releasePrefix = "PC-Monitor-Compact-v";
            string releaseName = Path.GetFileNameWithoutExtension(args[2]);
            Version release;
            if (translator && releaseName.StartsWith(releasePrefix, StringComparison.OrdinalIgnoreCase) &&
                Version.TryParse(releaseName.Substring(releasePrefix.Length), out release))
                original.Name.Version = new Version(release.Major, release.Minor,
                    Math.Max(0, release.Build), Math.Max(0, release.Revision));
            else
                original.Name.Version = new Version(1, translator ? 42 : 2, 0, 0);
            original.Write(args[2]);
        }
    }
}
