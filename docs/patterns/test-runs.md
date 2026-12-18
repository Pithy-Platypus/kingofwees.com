# Test runs: one Vite, quiet output

## A store test starts one container, not the AppHost

**The incident (2026-12-18).** A full `dotnet test` sometimes failed every E2E test with `Page.GotoAsync: Timeout 30000ms exceeded` — about 22 minutes of timeouts — and sometimes passed. During that day's package pass three full runs passed before Wallie's `dotnet clean && dotnet build && dotnet test --no-build` failed, and the next run of the same command failed the same way.

**The cause.** Vite has a lock from 8.4.0 on (read in the published packages: 8.3.8's CLI has none; 8.4.0, 8.4.1, 8.4.2 and 8.4.4 have it), and the repo went from 8.3.8 to 8.4.1 on 2026-12-11 (`d45e895`): a second dev server for the same project exits with `Found another Vite dev process for this project at … Pass --bypass-lock to bypass this check` (plugin `vite:command-lock`). `MongoAppFixture` and `BlobAppFixture` each started the whole AppHost — both containers, a build and run of the server, `bun install` and Vite — for every test class that used them (seven), and `dotnet test` runs both test projects at once. Eight AppHosts raced for the one Vite; when the E2E run's lost, its pages never loaded. `AppFixture` waited only for the `webfrontend` resource to be `Running`, which a process that exits a second later also reaches.

This fits the run of 2026-12-11 in which all 44 E2E tests failed and then passed alone (PLAN.md, the .NET 11 section, step 7): the first day on Vite 8.4. The two earlier notes of every E2E test timing out (Slice 3, on Vite before 8.4) had no lock to lose and stay unexplained.

**The fix.**

- `StoreTestAppHost.StartAsync(container)` (`source/tests/KingOfWees.Server.Tests/`) removes every resource but the named container and those under it before the AppHost starts. The store tests never needed the rest.
- `AppFixture` asks the frontend for its page before any test runs, so a Vite that did not start fails the run once (after the three-minute startup limit, with Vite's own error in the output) and not 45 times.

**Measured** (same machine, `dotnet test --no-build`, 648 tests): server tests 26–29 s → 19–21 s; the full run 75 s → 55–60 s.

**Declined: one Mongo container for all six store-test classes** (an assembly fixture in place of the class fixtures). Tried the same day: 27 s against 19 s, twice.

**Not tried:** `dotnet test` while `aspire run` is up. By the same lock the E2E run's Vite should exit; `source/README.md` already said not to run both.

## What a test run prints

A passing `dotnet test` printed about 15,000 lines, nearly all of them the containers' and the server's own logs. Now:

- AppHost logs in tests are kept from Warning up (the fixtures' logging filter), less the health probes, which fail as they should until a container is ready. What a resource writes to its error stream is logged as an error and still shows — that is how Vite's lock message was found. One line of it is always there: `$ vite --port …`, which Bun echoes to the error stream.
- The in-process server of the API tests (`KingApiFactory`) has no console logger. Tests that read logs add their own provider.

Vitest printed four kinds of noise, all from the tests and none from the site:

| Message | Cause | Fix |
|---|---|---|
| `MISSING_TRANSLATION … "photo.alt.entry"` | `messages.test.tsx` made its `intl` without `defaultLocale`; react-intl's default is `en`, and `en-US` is not `en`, so each default message counted as a fallback | `defaultLocale: 'en-US'` |
| `Not implemented: Window's scrollTo() method` | jsdom has no scrolling; `navigate()` scrolls each new page to its top | a stand-in `window.scrollTo` in `src/test/setup.ts` |
| `Encountered two children with the same key, r-mergePlaces` | the test's `record()` built its id from the action, and one test lists two merges | a counter |
| `The current testing environment is not configured to support act(...)` | `admin.test.tsx` and `App.test.tsx` took `act` from `react`; Testing Library's own `act` sets the flag React looks for | import it from `@testing-library/react` |

A fifth, `Not implemented: navigation to another Document`, comes from three tests that leave a modified click on a link to the browser on purpose. `setup.ts` drops that one message; everything else jsdom reports still prints.

## jsdom 31.3.0 and Vitest 5.1.2

jsdom 31.3.0 fails 15 tests: Vitest throws `Vitest cannot read the bytes of a jsdom Blob` from `URL.createObjectURL` (`PhotoSlot.tsx`). 31.2.0 passes. Retry with the first Vitest after 5.1.2.
