
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Mono.Cecil;
using Mono.Cecil.Cil;

using CecilMethodAttributes = Mono.Cecil.MethodAttributes;
using CecilFieldAttributes = Mono.Cecil.FieldAttributes;
using CecilTypeAttributes = Mono.Cecil.TypeAttributes;

if (args.Length != 2)
{
    Console.WriteLine("Usage: patcher <original.dll> <patched.dll>");
    return;
}

string input = Path.GetFullPath(args[0]);
string output = Path.GetFullPath(args[1]);

if (!File.Exists(input))
    throw new FileNotFoundException("Original DLL not found", input);

if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase))
    throw new Exception("Input and output must be different files.");

if (File.Exists(output))
    throw new Exception("Output already exists. Refusing to overwrite it.");
var resolver = new DefaultAssemblyResolver();

resolver.AddSearchDirectory(Path.GetDirectoryName(input)!);
resolver.AddSearchDirectory(AppDomain.CurrentDomain.BaseDirectory);

// NGENUITY.Common.dll and the other app dependencies live beside the
// installed NGENUITY.dll, not in the isolated patcher's input folder.
string installedAppDirectory = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "NGENUITY",
    "current");

if (Directory.Exists(installedAppDirectory))
{
    resolver.AddSearchDirectory(installedAppDirectory);
    Console.WriteLine($"Added dependency search directory: {installedAppDirectory}");
}

var readerParameters = new ReaderParameters
{
    AssemblyResolver = resolver
};

using var assembly = AssemblyDefinition.ReadAssembly(input, readerParameters);
var module = assembly.MainModule;

if (assembly.Name.Name != "NGENUITY" ||
    assembly.Name.Version?.ToString() != "3.3.1.0")
{
    throw new Exception("Expected NGENUITY assembly version 3.3.1.0. No changes made.");
}

TypeDefinition GetType(string fullName) =>
    module.GetTypes().Single(t => t.FullName == fullName);

MethodDefinition GetMethod(TypeDefinition type, string name) =>
    type.Methods.Single(m => m.Name == name);

var app = GetType("HXN.App");
var launcher = GetType(
    "HXN.Services.Launchers.AudioEngineLauncherService");

// Add a helper type to the assembly.
var guard = new TypeDefinition(
    "HXN",
    "CecilShutdownGuard",
    CecilTypeAttributes.NotPublic |
    CecilTypeAttributes.Abstract |
    CecilTypeAttributes.Sealed |
    CecilTypeAttributes.Class,
    module.TypeSystem.Object);

module.Types.Add(guard);

// Volatile static Boolean: visible across threads.
var volatileBool = new RequiredModifierType(
    module.ImportReference(
        typeof(System.Runtime.CompilerServices.IsVolatile)),
    module.TypeSystem.Boolean);

var shuttingDown = new FieldDefinition(
    "IsShuttingDown",
    CecilFieldAttributes.Assembly | CecilFieldAttributes.Static,
    volatileBool);

guard.Fields.Add(shuttingDown);

// Insert IsShuttingDown = true at the beginning of
// both async-void event handler wrappers.
void MarkShutdown(MethodDefinition method)
{
    if (!method.HasBody || method.ReturnType.FullName != "System.Void")
        throw new Exception($"Unexpected method shape: {method.FullName}");

    var il = method.Body.GetILProcessor();
    var first = method.Body.Instructions.First();

    il.InsertBefore(first, Instruction.Create(OpCodes.Ldc_I4_1));
    il.InsertBefore(first, Instruction.Create(OpCodes.Stsfld, shuttingDown));

    Console.WriteLine($"Patched shutdown entry: {method.Name}");
}

MarkShutdown(GetMethod(app, "OnDesktopShutdownRequested"));
MarkShutdown(GetMethod(app, "OnDesktopExit"));

// For OnLauncherExited, return without scheduling a
// restart when application shutdown has begun.
void BlockExitedHandler(MethodDefinition method)
{
    if (!method.HasBody || method.ReturnType.FullName != "System.Void")
        throw new Exception($"Unexpected exited handler: {method.FullName}");

    var il = method.Body.GetILProcessor();
    var first = method.Body.Instructions.First();

    il.InsertBefore(first, Instruction.Create(OpCodes.Ldsfld, shuttingDown));
    il.InsertBefore(first, Instruction.Create(OpCodes.Brfalse, first));
    il.InsertBefore(first, Instruction.Create(OpCodes.Ret));

    Console.WriteLine("Patched OnLauncherExited entry");
}

BlockExitedHandler(GetMethod(launcher, "OnLauncherExited"));

// For new StartAsync calls, return Task.FromResult(false)
// during application shutdown.
var fromResultDefinition = module.ImportReference(
    typeof(Task).GetMethods()
        .Single(m => m.Name == "FromResult" &&
                     m.IsGenericMethodDefinition));

var fromResultBool = new GenericInstanceMethod(fromResultDefinition);
fromResultBool.GenericArguments.Add(module.TypeSystem.Boolean);

var startAsync = GetMethod(launcher, "StartAsync");

if (!startAsync.HasBody ||
    startAsync.ReturnType.FullName != "System.Threading.Tasks.Task`1<System.Boolean>")
{
    throw new Exception("Unexpected StartAsync signature.");
}

{
    var il = startAsync.Body.GetILProcessor();
    var first = startAsync.Body.Instructions.First();

    il.InsertBefore(first, Instruction.Create(OpCodes.Ldsfld, shuttingDown));
    il.InsertBefore(first, Instruction.Create(OpCodes.Brfalse, first));
    il.InsertBefore(first, Instruction.Create(OpCodes.Ldc_I4_0));
    il.InsertBefore(first, Instruction.Create(OpCodes.Call, fromResultBool));
    il.InsertBefore(first, Instruction.Create(OpCodes.Ret));

    Console.WriteLine("Patched StartAsync entry");
}

// Add a replacement for Process.Start(ProcessStartInfo).
// It checks the shutdown flag immediately before launch.
var processStart = typeof(Process).GetMethod(
    nameof(Process.Start),
    new[] { typeof(ProcessStartInfo) })!;

var processStartRef = module.ImportReference(processStart);

var guardedStart = new MethodDefinition(
    "StartProcessUnlessShuttingDown",
    CecilMethodAttributes.Assembly |
    CecilMethodAttributes.Static |
    CecilMethodAttributes.HideBySig,
    module.ImportReference(typeof(Process)));

guardedStart.Parameters.Add(
    new ParameterDefinition(
        "info",
        Mono.Cecil.ParameterAttributes.None,
        module.ImportReference(typeof(ProcessStartInfo))));

guard.Methods.Add(guardedStart);

{
    var il = guardedStart.Body.GetILProcessor();
    var allowed = Instruction.Create(OpCodes.Ldarg_0);

    var exceptionCtor = module.ImportReference(
        typeof(InvalidOperationException).GetConstructor(
            new[] { typeof(string) })!);

    il.Append(Instruction.Create(OpCodes.Ldsfld, shuttingDown));
    il.Append(Instruction.Create(OpCodes.Brfalse, allowed));
    il.Append(Instruction.Create(
        OpCodes.Ldstr, "Audio engine launch blocked during shutdown."));
    il.Append(Instruction.Create(OpCodes.Newobj, exceptionCtor));
    il.Append(Instruction.Create(OpCodes.Throw));
    il.Append(allowed);
    il.Append(Instruction.Create(OpCodes.Call, processStartRef));
    il.Append(Instruction.Create(OpCodes.Ret));
}

// Locate the compiler-generated async state machine.
TypeDefinition GetAsyncStateMachine(MethodDefinition method)
{
    var attribute = method.CustomAttributes.Single(a =>
        a.AttributeType.FullName ==
        "System.Runtime.CompilerServices.AsyncStateMachineAttribute");

    var reference = (TypeReference)attribute.ConstructorArguments[0].Value;
    return reference.Resolve()
        ?? throw new Exception("Cannot resolve async state machine.");
}

var stateMachine = GetAsyncStateMachine(startAsync);
var moveNext = GetMethod(stateMachine, "MoveNext");

int replaced = 0;

foreach (var instruction in moveNext.Body.Instructions)
{
    if (instruction.OpCode == OpCodes.Call &&
        instruction.Operand is MethodReference reference &&
        reference.DeclaringType.FullName == "System.Diagnostics.Process" &&
        reference.Name == "Start" &&
        reference.Parameters.Count == 1 &&
        reference.Parameters[0].ParameterType.FullName ==
            "System.Diagnostics.ProcessStartInfo")
    {
        instruction.Operand = guardedStart;
        replaced++;
    }
}

if (replaced != 1)
{
    throw new Exception(
        $"Expected exactly one Process.Start call, found {replaced}. " +
        "No patched DLL was written.");
}

Console.WriteLine("Patched Process.Start in StartAsync state machine");

// Only write after all expected structures were found.
assembly.Write(output);

// Basic metadata read-back verification.
using (var check = AssemblyDefinition.ReadAssembly(output))
{
    var helper = check.MainModule.GetTypes().Single(t =>
        t.FullName == "HXN.CecilShutdownGuard");

    if (!helper.Methods.Any(m =>
            m.Name == "StartProcessUnlessShuttingDown"))
    {
        File.Delete(output);
        throw new Exception("Read-back verification failed.");
    }
}

Console.WriteLine();
Console.WriteLine("PATCH CREATED: " + output);
Console.WriteLine("Original DLL was not modified.");
Console.WriteLine("Not runtime-tested. Do not install yet.");
