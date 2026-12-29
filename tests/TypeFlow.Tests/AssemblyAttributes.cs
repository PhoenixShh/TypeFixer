using System.Runtime.InteropServices;

// Test-only P/Invokes (user32) load from System32 as well.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
