// Halka Emulator. Copyright 2026 phpcarry32 and the Halka Emulator contributors. https://github.com/phpcarry32/Halka-Emulator
// SPDX-License-Identifier: Apache-2.0. The license (section 4) requires keeping this notice and the NOTICE file.

using System.Text;
using Halka.Cli;
using Halka.Core;

Console.OutputEncoding = Encoding.UTF8;
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
try
{
    return await new Commands(new HalkaPaths(), Console.In, Console.Out).RunAsync(args, cts.Token);
}
catch (OperationCanceledException) { Console.Error.WriteLine("Cancelled."); return 130; }
catch (HalkaException e) { Console.Error.WriteLine("Error: " + e.Message); return 1; }
catch (Grpc.Core.RpcException) { Console.Error.WriteLine("Error: The emulator stopped answering. Try: halka status"); return 1; }
catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
{
    Console.Error.WriteLine("Error: " + e.Message);
    return 1;
}
