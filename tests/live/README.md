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

## Prohibitions and time limits

- **Do not call the Revit MCP and the Rhino MCP at the same time.** Rhino runs in the same Revit process;
  simultaneous calls make one of them time out. Call them one after the other.
- Do not call `mcp__revit__say_hello` (it opens a modal dialog that blocks Revit).
- One MCP call has a time limit. If a run gets close to the timeout, split it with `-Filter`
  (for example per class or per name prefix). If a timeout happens, wait and try once more
  with a narrower filter; do not retry over and over.
- Every build adds one assembly to the Revit process (it cannot be unloaded). This is normal for a test
  session; restart Revit now and then when a session gets very long.
