# Live tests in Revit

Tests of the `Revit` layer run in a **running** Revit 2026 through the Revit MCP, without a restart.
The project `tests/DID.RirKit.LiveTests` includes the `DID.RirKit.Core` and `DID.RirKit.Revit` sources
directly (no ProjectReference), so the build output is **a single DLL**.

## How to run

1. In the repo folder:

   ```powershell
   powershell -ExecutionPolicy Bypass -File tools\live-test.ps1 -Filter Smoke
   ```

   The script builds into `tests/DID.RirKit.LiveTests/bin/live/` with the unique assembly name
   `DIDLive_<yyyyMMddHHmmss>`, then prints a C# snippet.
2. Paste the snippet as is into `mcp__revit__send_code_to_revit`.
3. The result is lines `PASS name` / `FAIL name: message`, ending with `TOTAL n PASS m FAIL k`.

After changing code, repeat steps 1 and 2. The DLL is loaded with `Assembly.Load(byte[])`, so the
file is not locked and the new assembly name makes Revit load the new version without a restart.
Do not copy the DLL into the Revit/Rhino installation or add-in folders.

## Writing tests

```csharp
[LiveTest]
public static void Test_Name(Document doc) { ... }   // use Fixtures.AssertTrue / AssertNear
```

`-Filter` matches part of the method name (case-sensitive); an empty filter runs all tests.

## Rollback rules

- The `send_code_to_revit` template is already inside a transaction (`document.IsModifiable == true`).
  `LiveRunner` wraps **every** test in a `SubTransaction` that is **always rolled back**, also when
  the test fails or throws; the other tests keep running.
- If `IsModifiable` turns out to be `false`, the runner opens its own `Transaction` and rolls it back at the end.
- A test must not create its own `Transaction`, save, close or open documents.
- After adding a test that creates elements, check there is no trace: count the elements
  (`FilteredElementCollector`) before and after through `send_code_to_revit`; the counts must be equal.

## Tests that need no transaction (stairs)

`StairsEditScope` cannot start while a transaction is open, and the Revit MCP template is always inside one. Mark such tests
`[LiveTest(NoTransaction = true)]` (they open their own transactions; `RunAll` skips them) and run them with
`LiveRunner.RunAllNoTransaction(doc, filter)` from **RIR's idling action**, where `doc.IsModifiable == false`.
The runner wraps every test in a `TransactionGroup` that is always rolled back and fails a test whose element count changed.
Two Revit MCP calls, one at a time (build the DLL first with `tools\live-test.ps1`, which prints the DLL path):

```csharp
// call 1: queue the run
var doc = document;
var asm = System.Reflection.Assembly.Load(System.IO.File.ReadAllBytes(@"<DLL path>"));
var rn = asm.GetType("DID.RirKit.LiveTests.LiveRunner").GetMethod("RunAllNoTransaction");
var t = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "RhinoInside.Revit").GetType("RhinoInside.Revit.Revit");
var enq = t.GetMethod("EnqueueIdlingAction", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
AppDomain.CurrentDomain.SetData("did_live_result", "PENDING");
enq.Invoke(null, new object[] { (Action)(() => AppDomain.CurrentDomain.SetData("did_live_result", (string)rn.Invoke(null, new object[] { doc, "<filter>" }))) });
return "queued";
```

```csharp
// call 2 (a different text from call 1, e.g. add a comment): read the report
return (string)AppDomain.CurrentDomain.GetData("did_live_result");
```

Stair tests must use a `DeleteWarningsPreprocessor` for `StairsEditScope.Commit` (a warning dialog would freeze the MCP);
see `tests/live/stairs-spike.md`. Never call the Revit MCP and the Rhino MCP in parallel.

## Prohibitions and time limits

- **Do not call the Revit MCP and the Rhino MCP at the same time.** Rhino runs in the same Revit process;
  simultaneous calls make one of them time out. Call them one after the other.
- Do not call `ShowAllParameters` on a component from a test driver (it crashed Revit in a document without a canvas), and do not open `.gh` files with `GH_DocumentIO.Open` in a live Revit (a modal "Grasshopper IO" dialog freezes Revit). Build graphs from code.
- Do not call `mcp__revit__say_hello` (it opens a modal dialog that blocks Revit).
- One MCP call has a time limit. If a run gets close to the timeout, split it with `-Filter`
  (for example per class or per name prefix). If a timeout happens, wait and try once more
  with a narrower filter; do not retry over and over.
- Every build adds one assembly to the Revit process (it cannot be unloaded). This is normal for a test
  session; restart Revit now and then when a session gets very long.
