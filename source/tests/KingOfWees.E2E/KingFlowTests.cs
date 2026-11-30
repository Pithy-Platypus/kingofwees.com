using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using System.Text.Json;
using Microsoft.Playwright;

namespace KingOfWees.E2E;

// One class (admin flows in KingFlowTests.Admin.cs) so these run one after another against the shared database.
public sealed partial class KingFlowTests(AppFixture app)
{
    private static readonly AxeRunOptions Wcag22AA = new()
    {
        RunOnly = RunOnlyOptions.Tags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"]),
    };

    private static async Task AssertNoAxeViolations(IPage page)
    {
        // Scan the settled screen: mid-transition colors (e.g. a button fading to "pressed") fail contrast spuriously.
        await page.WaitForFunctionAsync("() => document.getAnimations().every(a => a.playState !== 'running')");
        var result = await page.RunAxe(Wcag22AA);
        var violations = result.Violations.Select(v =>
            $"{v.Id}: {v.Help} at {string.Join(", ", v.Nodes.Select(n => $"{n.Html} ({string.Join("; ", n.Any.Select(c => c.Message))})"))}");
        Assert.True(!violations.Any(), string.Join("\n", violations));
    }

    private static ILocator Button(IPage page, string name) =>
        page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    private static ILocator NameQuestion(IPage page) =>
        page.GetByRole(AriaRole.Heading, new() { Name = "What should neighbors call you?" });

    private static ILocator StatusChips(IPage page) =>
        page.GetByRole(AriaRole.List, new() { Name = "King’s status" }).GetByRole(AriaRole.Listitem);

    // Each test gets a fresh browser context, so its first log asks for a name.
    private static async Task SkipNameQuestion(IPage page)
    {
        await Assertions.Expect(NameQuestion(page)).ToBeFocusedAsync();
        await Button(page, "Skip").ClickAsync();
    }

    private static ILocator WhereQuestion(IPage page) => page.GetByRole(AriaRole.Heading, new() { Name = "Where is King?" });

    private static async Task SkipWhereQuestion(IPage page)
    {
        await Assertions.Expect(WhereQuestion(page)).ToBeFocusedAsync();
        await Button(page, "Log without a place").ClickAsync();
    }

    private static ILocator SpotChoice(IPage page, string name) =>
        page.GetByRole(AriaRole.Group, new() { Name = "Where did you feed him?" })
            .GetByRole(AriaRole.Radio, new() { Name = name, Exact = true });

    private static async Task<JsonElement> Status(IPage page)
    {
        var response = await page.APIRequest.GetAsync("/api/king/status");
        return JsonDocument.Parse(await response.TextAsync()).RootElement;
    }

    // Shared database: a unique name keeps one test's spot from matching another's.
    private static string UniqueSpotName(string prefix) => $"{prefix} {Guid.NewGuid().ToString()[..8]}";

    [Fact]
    public async Task A_child_logs_a_feeding_with_two_foods_and_the_home_screen_shows_it()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/");

        await Button(page, "I fed King").ClickAsync();
        await page.GetByLabel("Your first name or nickname").FillAsync("Sunny");
        await Button(page, "Save").ClickAsync();
        await Button(page, "Dry food").ClickAsync();
        await Button(page, "Treats").ClickAsync();
        await Button(page, "Log feeding").ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Feast logged!" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Logging as Sunny")).ToBeVisibleAsync();
        await Button(page, "Done").ClickAsync();

        await Assertions.Expect(StatusChips(page)).ToHaveTextAsync(["Fed & seen just now"]);
        await Assertions.Expect(page.GetByText("Fed by Sunny").First).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Dry food and Treats").First).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("King is content");
    }

    [Fact]
    public async Task A_sighting_can_be_undone_right_away()
    {
        var page = await app.NewPageAsync();
        var sightingsBefore = await CountSightingsAfterFreshLoad(page);

        await Button(page, "I saw King").ClickAsync();
        await SkipNameQuestion(page);
        await SkipWhereQuestion(page);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Thanks for spotting King!" })).ToBeVisibleAsync();
        await Button(page, "Undo").ClickAsync();
        await Assertions.Expect(Button(page, "I saw King")).ToBeVisibleAsync();

        // A fresh load, so the count comes from the server rather than the status held before the sighting.
        Assert.Equal(sightingsBefore, await CountSightingsAfterFreshLoad(page));
    }

    [Fact]
    public async Task The_feeding_flow_works_with_only_a_keyboard()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/");
        await Assertions.Expect(Button(page, "I fed King")).ToBeVisibleAsync();

        await TabUntilFocused(page, "I fed King");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(NameQuestion(page)).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.TypeAsync("Kit");
        await page.Keyboard.PressAsync("Enter");
        await TabUntilFocused(page, "Treats");
        await page.Keyboard.PressAsync("Enter");
        await TabUntilFocused(page, "Log feeding");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Feast logged!" })).ToBeFocusedAsync();
        await TabUntilFocused(page, "Done");
        await page.Keyboard.PressAsync("Enter");

        await Assertions.Expect(page.GetByText("Fed by Kit").First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Every_screen_meets_WCAG_2_2_AA()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/");
        await Assertions.Expect(Button(page, "I fed King")).ToBeVisibleAsync();
        await AssertNoAxeViolations(page);

        await Button(page, "I fed King").ClickAsync();
        await Assertions.Expect(NameQuestion(page)).ToBeVisibleAsync();
        await AssertNoAxeViolations(page);

        await Button(page, "Skip").ClickAsync();
        await Assertions.Expect(Button(page, "Wet food")).ToBeVisibleAsync();
        await AssertNoAxeViolations(page);

        await Button(page, "Wet food").ClickAsync();
        await AssertNoAxeViolations(page);
        await Button(page, "Log feeding").ClickAsync();
        await Assertions.Expect(Button(page, "Done")).ToBeVisibleAsync();
        await AssertNoAxeViolations(page);
    }

    [Fact]
    public async Task A_skipped_name_can_be_added_with_change_to_this_entry_and_is_then_remembered()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/");

        await Button(page, "I saw King").ClickAsync();
        await SkipNameQuestion(page);
        await SkipWhereQuestion(page);
        await Assertions.Expect(page.GetByText("Logging as a neighbor")).ToBeVisibleAsync();
        await Button(page, "change").ClickAsync();
        await page.GetByLabel("Your first name or nickname").FillAsync("Moonbeam");
        await Button(page, "Save").ClickAsync();
        await Assertions.Expect(page.GetByText("Logging as Moonbeam")).ToBeVisibleAsync();
        await Button(page, "Done").ClickAsync();
        // The entry just logged took the new name too.
        await Assertions.Expect(page.GetByText("Seen by Moonbeam").First).ToBeVisibleAsync();

        // A reload proves the name lives in the browser, not just in the page.
        await page.ReloadAsync();
        await Button(page, "I saw King").ClickAsync();
        await SkipWhereQuestion(page);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Thanks for spotting King!" })).ToBeVisibleAsync();
        await Button(page, "Done").ClickAsync();
        await Assertions.Expect(page.GetByText("Seen by Moonbeam").First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Food_left_out_does_not_count_as_seeing_him()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/");
        await Button(page, "I saw King").ClickAsync();
        await SkipNameQuestion(page);
        await SkipWhereQuestion(page);
        await Button(page, "Done").ClickAsync();

        await Button(page, "I fed King").ClickAsync();
        await page.GetByRole(AriaRole.Checkbox, new() { Name = "I left food out (didn’t see him)" }).CheckAsync();
        await Button(page, "Log feeding").ClickAsync();
        await Button(page, "Done").ClickAsync();

        await Assertions.Expect(StatusChips(page)).ToHaveTextAsync(["Fed just now", "Seen just now"]);
    }

    [Fact]
    public async Task I_m_near_him_now_sends_only_a_rounded_location_and_home_maps_it()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/");
        await Button(page, "I saw King").ClickAsync();
        await SkipNameQuestion(page);
        await Assertions.Expect(WhereQuestion(page)).ToBeFocusedAsync();

        var sent = await page.RunAndWaitForRequestAsync(
            () => Button(page, "I’m near him now").ClickAsync(), "**/api/king/sightings");

        // The browser itself rounds: the precise fix never leaves the device.
        var location = JsonDocument.Parse(sent.PostData!).RootElement.GetProperty("location");
        Assert.Equal(45.525, location.GetProperty("latitude").GetDouble());
        Assert.Equal(-122.679, location.GetProperty("longitude").GetDouble());
        await Button(page, "Done").ClickAsync();
        var map = page.GetByRole(AriaRole.Region, new() { Name = "Last fed & seen" });
        await Assertions.Expect(map.Locator(".map-marker").First).ToBeVisibleAsync();
        await AssertNoAxeViolations(page);
    }

    [Fact]
    public async Task A_sighting_is_placed_by_dragging_the_map_under_the_pin()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/");
        await Button(page, "I saw King").ClickAsync();
        await SkipNameQuestion(page);
        var map = page.GetByRole(AriaRole.Region, new() { Name = "Map of where you saw King" });
        await Assertions.Expect(map.Locator(".map-pin")).ToBeVisibleAsync();
        // An untouched map has picked nothing; "Log without a place" is the only other way on.
        await Assertions.Expect(Button(page, "Log sighting here")).ToHaveCountAsync(0);
        await AssertNoAxeViolations(page);

        // What Wallie's tester did: move the map, then look for the button to log.
        await map.ScrollIntoViewIfNeededAsync(); // mouse coordinates are the viewport's: the map's middle must be on screen
        var box = (await map.BoundingBoxAsync())!;
        await page.Mouse.MoveAsync(box.X + box.Width / 2, box.Y + box.Height / 2);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(box.X + box.Width / 2 - 60, box.Y + box.Height / 2 - 40, new() { Steps = 5 });
        await page.Mouse.UpAsync();
        await AssertNoAxeViolations(page);
        await Button(page, "Log sighting here").ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Thanks for spotting King!" })).ToBeVisibleAsync();

        // The middle of the map is its center, give or take a block.
        var location = (await Status(page)).GetProperty("lastSeen").GetProperty("location");
        Assert.InRange(location.GetProperty("latitude").GetDouble(), AppFixture.MapLatitude - 0.002, AppFixture.MapLatitude + 0.002);
        Assert.InRange(location.GetProperty("longitude").GetDouble(), AppFixture.MapLongitude - 0.002, AppFixture.MapLongitude + 0.002);
    }

    [Fact]
    public async Task A_sighting_can_be_placed_on_the_map_with_only_a_keyboard()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/");
        await Button(page, "I saw King").ClickAsync();
        await SkipNameQuestion(page);
        await Assertions.Expect(WhereQuestion(page)).ToBeFocusedAsync();

        // Leaflet's map takes focus with Tab, and arrow keys move it under the pin.
        for (var i = 0; i < 20 && !await page.EvaluateAsync<bool>("() => document.activeElement?.classList.contains('leaflet-container') ?? false"); i++)
            await page.Keyboard.PressAsync("Tab");
        for (var i = 0; i < 3; i++)
            await page.Keyboard.PressAsync("ArrowUp");
        // Each pan animates; the button appears once the map has moved.
        await Assertions.Expect(Button(page, "Log sighting here")).ToBeVisibleAsync();
        await TabUntilFocused(page, "Log sighting here");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Thanks for spotting King!" })).ToBeFocusedAsync();

        // Moved north of the center, by no more than a couple of blocks.
        var location = (await Status(page)).GetProperty("lastSeen").GetProperty("location");
        Assert.InRange(location.GetProperty("latitude").GetDouble(), AppFixture.MapLatitude + 0.0005, AppFixture.MapLatitude + 0.003);
        Assert.Equal(AppFixture.MapLongitude, location.GetProperty("longitude").GetDouble());
    }

    [Fact]
    public async Task A_new_feeding_spot_is_added_on_the_map_used_and_picked_again_next_time()
    {
        var page = await app.NewPageAsync();
        var name = UniqueSpotName("Gate");
        await page.GotoAsync("/");
        await Button(page, "I fed King").ClickAsync();
        await SkipNameQuestion(page);

        await Assertions.Expect(SpotChoice(page, "No spot")).ToBeCheckedAsync();
        await AssertNoAxeViolations(page);
        await Button(page, "Somewhere new").ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Add a feeding spot" })).ToBeFocusedAsync();
        await page.GetByLabel("Name this spot").FillAsync(name);
        await Button(page, "Use where I am").ClickAsync();
        await Assertions.Expect(page.GetByText("Place picked.")).ToBeVisibleAsync();
        await AssertNoAxeViolations(page);
        await Button(page, "Save spot").ClickAsync();

        await Assertions.Expect(SpotChoice(page, name)).ToBeCheckedAsync();
        await AssertNoAxeViolations(page);
        await Button(page, "Log feeding").ClickAsync();
        await Button(page, "Done").ClickAsync();
        await Assertions.Expect(page.GetByText($"at {name}").First).ToBeVisibleAsync();

        await Button(page, "I fed King").ClickAsync();
        await Assertions.Expect(SpotChoice(page, name)).ToBeCheckedAsync();
    }

    [Fact]
    public async Task A_new_spot_added_from_a_sighting_logs_the_sighting_there_and_is_offered_to_feeders_unpicked()
    {
        var page = await app.NewPageAsync();
        var name = UniqueSpotName("Hedge");
        await page.GotoAsync("/");
        await Button(page, "I saw King").ClickAsync();
        await SkipNameQuestion(page);
        await Assertions.Expect(WhereQuestion(page)).ToBeFocusedAsync();

        await Button(page, "Somewhere new").ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Add a spot" })).ToBeFocusedAsync();
        await page.GetByLabel("Name this spot").FillAsync(name);
        await Button(page, "Use where I am").ClickAsync();
        await Assertions.Expect(page.GetByText("Place picked.")).ToBeVisibleAsync();
        await AssertNoAxeViolations(page);
        await Button(page, "Save spot").ClickAsync();

        // Saving the spot logs the sighting there, like every other place choice on "Where is King?".
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Thanks for spotting King!" })).ToBeFocusedAsync();
        var spots = JsonDocument.Parse(await (await page.APIRequest.GetAsync("/api/king/spots")).TextAsync()).RootElement;
        var spotLocation = spots.EnumerateArray().Single(s => s.GetProperty("name").GetString() == name).GetProperty("location");
        var seenLocation = (await Status(page)).GetProperty("lastSeen").GetProperty("location");
        Assert.Equal(spotLocation.GetProperty("latitude").GetDouble(), seenLocation.GetProperty("latitude").GetDouble());
        Assert.Equal(spotLocation.GetProperty("longitude").GetDouble(), seenLocation.GetProperty("longitude").GetDouble());
        await Button(page, "Done").ClickAsync();
        // Other tests' spots share this GPS point, so Home may name any of them: only "near" is certain.
        await Assertions.Expect(page.GetByText("Seen just now · near ")).ToBeVisibleAsync();

        // The spot is now a choice for feeders, but a sighting never picks next time's feeding spot.
        await Button(page, "I fed King").ClickAsync();
        await Assertions.Expect(SpotChoice(page, name)).ToBeVisibleAsync();
        await Assertions.Expect(SpotChoice(page, "No spot")).ToBeCheckedAsync();
    }

    [Fact]
    public async Task The_home_map_shows_both_the_feeding_spot_and_a_sighting_placed_away_from_it()
    {
        var page = await app.NewPageAsync();
        await page.SetViewportSizeAsync(390, 844); // a phone: the home map is narrow
        await page.GotoAsync("/");
        await Button(page, "I fed King").ClickAsync();
        await SkipNameQuestion(page);
        await Button(page, "Somewhere new").ClickAsync();
        await page.GetByLabel("Name this spot").FillAsync(UniqueSpotName("Steps"));
        // A tap on the pin picks the map center, away from the device's position.
        await page.GetByRole(AriaRole.Region, new() { Name = "Map of where you fed King" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Place picked.")).ToBeVisibleAsync();
        await Button(page, "Save spot").ClickAsync();
        await Button(page, "Log feeding").ClickAsync();
        await Button(page, "Done").ClickAsync();

        await Button(page, "I saw King").ClickAsync();
        // The test browser's GPS position is a couple of hundred meters from the map center.
        await Button(page, "I’m near him now").ClickAsync();
        await Button(page, "Done").ClickAsync();

        var homeMap = page.GetByRole(AriaRole.Region, new() { Name = "Last fed & seen" });
        await AssertInside(homeMap, homeMap.Locator(".map-marker-fed"));
        await AssertInside(homeMap, homeMap.Locator(".map-marker-seen"));
    }

    private static async Task AssertInside(ILocator frame, ILocator marker)
    {
        await Assertions.Expect(marker).ToHaveCountAsync(1);
        await Assertions.Expect(frame).ToBeVisibleAsync();
        // Let any pan or zoom animation finish before measuring.
        await frame.Page.WaitForFunctionAsync("() => document.getAnimations().every(a => a.playState !== 'running')");
        var f = (await frame.BoundingBoxAsync())!;
        var m = await marker.BoundingBoxAsync();
        Assert.NotNull(m);
        // The whole marker, at full size: Leaflet clips an off-screen marker to a sliver at the map's edge.
        Assert.True(
            m.Width >= 16 && m.X >= f.X && m.Y >= f.Y && m.X + m.Width <= f.X + f.Width && m.Y + m.Height <= f.Y + f.Height,
            $"Marker ({m.X:0}, {m.Y:0}, {m.Width:0}×{m.Height:0}) is not fully inside the map ({f.X:0}, {f.Y:0}, {f.Width:0}×{f.Height:0}).");
    }

    [Fact]
    public async Task Main_actions_are_big_enough_for_small_fingers_and_shaky_hands()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/");

        foreach (var name in new[] { "I saw King", "I fed King" })
        {
            var box = await Button(page, name).BoundingBoxAsync();
            Assert.NotNull(box);
            Assert.True(box.Width >= 48 && box.Height >= 48, $"{name} is {box.Width}x{box.Height}px; minimum is 48x48.");
        }
    }

    [Fact]
    public async Task The_pseudo_locale_translates_the_page_and_sets_its_language()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/?locale=en-XA");
        var heading = page.GetByRole(AriaRole.Heading, new() { Level = 1 });
        await Assertions.Expect(heading).ToBeVisibleAsync();

        Assert.Equal("en-XA", await page.Locator("html").GetAttributeAsync("lang"));
        Assert.DoesNotContain("King is", await heading.TextContentAsync());
        Assert.DoesNotContain("I fed King", await page.Locator("body").InnerTextAsync());
    }

    [Fact]
    public async Task Footer_links_open_About_and_Privacy_in_place_and_both_meet_WCAG()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/");
        await Assertions.Expect(Button(page, "I fed King")).ToBeVisibleAsync();
        // Survives in-app navigation, but not a full page load.
        await page.EvaluateAsync("() => { window.__stillSamePage = true; }");
        var footer = page.GetByRole(AriaRole.Contentinfo);

        await footer.GetByRole(AriaRole.Link, new() { Name = "About", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1, Name = "About King" })).ToBeFocusedAsync();
        await Assertions.Expect(page).ToHaveTitleAsync("About · King of Wees");
        await AssertNoAxeViolations(page);

        await footer.GetByRole(AriaRole.Link, new() { Name = "Privacy", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1, Name = "Privacy" })).ToBeFocusedAsync();
        await Assertions.Expect(page).ToHaveTitleAsync("Privacy · King of Wees");
        await AssertNoAxeViolations(page);

        Assert.True(await page.EvaluateAsync<bool>("() => window.__stillSamePage === true"), "A footer link reloaded the page.");
    }

    [Fact]
    public async Task A_page_s_heading_takes_focus_without_a_ring_but_controls_reached_by_keyboard_keep_theirs()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/");
        await Assertions.Expect(Button(page, "I fed King")).ToBeVisibleAsync();

        // Opened with the keyboard, so the browser shows focus where it can: the heading still takes focus (screen
        // readers start there) but, being no control, draws no ring (Wallie saw a black box around it).
        await page.GetByRole(AriaRole.Contentinfo).GetByRole(AriaRole.Link, new() { Name = "History", Exact = true }).FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        var heading = page.GetByRole(AriaRole.Heading, new() { Level = 1, Name = "King’s history" });
        await Assertions.Expect(heading).ToBeFocusedAsync();
        Assert.Equal("none", await heading.EvaluateAsync<string>("h => getComputedStyle(h).outlineStyle"));

        await page.Keyboard.PressAsync("Shift+Tab");
        var back = page.GetByRole(AriaRole.Link, new() { Name = "Back to King" });
        await Assertions.Expect(back).ToBeFocusedAsync();
        Assert.Equal("solid", await back.EvaluateAsync<string>("a => getComputedStyle(a).outlineStyle"));
        Assert.NotEqual("0px", await back.EvaluateAsync<string>("a => getComputedStyle(a).outlineWidth"));
    }

    [Fact]
    public async Task A_shared_link_to_the_privacy_page_opens_it_directly()
    {
        var page = await app.NewPageAsync();

        await page.GotoAsync("/privacy");

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1, Name = "Privacy" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task The_history_maps_a_spot_on_the_right_layer_and_lists_every_entry()
    {
        var page = await app.NewPageAsync();
        var spotName = UniqueSpotName("History");
        var nickname = $"H{Guid.NewGuid().ToString()[..6]}";
        // A block of its own, well away from the other tests' places.
        var place = new { latitude = 45.541, longitude = -122.701 };
        var spot = await PostJson(page, "/api/king/spots", new { reporterKey = "e2e-history", name = spotName, location = place });
        await PostJson(page, "/api/king/feedings", new
        {
            reporterKey = "e2e-history", reporterName = nickname, foods = new[] { "wet" }, sawKing = false,
            spotId = spot.GetProperty("id").GetString(),
        });
        var places = page.GetByRole(AriaRole.List, new() { Name = "Places, busiest first" }).GetByRole(AriaRole.Listitem);

        await page.GotoAsync("/history");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1, Name = "King’s history" })).ToBeFocusedAsync();
        await Assertions.Expect(page.GetByText("Loading the heat map…")).ToBeHiddenAsync();
        // Food only left out: not where he's seen… (other blocks may still be named "About … m from" this spot.)
        await Assertions.Expect(places.Filter(new() { HasText = $"Near {spotName}" })).ToHaveCountAsync(0);
        await AssertNoAxeViolations(page);

        // …but where he's fed, drawn on the map and named in the list.
        await Button(page, "Where he’s fed").ClickAsync();
        await Assertions.Expect(places.Filter(new() { HasText = spotName })).ToHaveTextAsync($"{spotName}1 feeding");
        var fedMap = page.GetByRole(AriaRole.Region, new() { Name = "Map of where King is fed" });
        await Assertions.Expect(fedMap.Locator(".map-marker-heat")).Not.ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = $"Fed by {nickname}" }))
            .ToContainTextAsync($"Wet food · at {spotName} · left food out");
        await AssertNoAxeViolations(page);

        // A sighting there puts the block on the seen layer, named after the spot.
        await PostJson(page, "/api/king/sightings", new { reporterKey = "e2e-history", reporterName = nickname, location = place });
        await page.ReloadAsync();
        await Button(page, "7 days").ClickAsync();
        await Assertions.Expect(places.Filter(new() { HasText = $"Near {spotName}" })).ToHaveTextAsync($"Near {spotName}1 sighting");
        await AssertNoAxeViolations(page);
    }

    [Fact]
    public async Task History_opens_in_place_from_the_footer_and_works_with_only_a_keyboard()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/");
        await Assertions.Expect(Button(page, "I fed King")).ToBeVisibleAsync();
        await page.EvaluateAsync("() => { window.__stillSamePage = true; }");
        var heading = page.GetByRole(AriaRole.Heading, new() { Level = 1, Name = "King’s history" });

        await page.GetByRole(AriaRole.Contentinfo).GetByRole(AriaRole.Link, new() { Name = "History", Exact = true }).ClickAsync();
        await Assertions.Expect(heading).ToBeFocusedAsync();
        await Assertions.Expect(page).ToHaveTitleAsync("History · King of Wees");
        Assert.True(await page.EvaluateAsync<bool>("() => window.__stillSamePage === true"), "A history link reloaded the page.");

        await TabUntilFocused(page, "Where he’s fed");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(Button(page, "Where he’s fed")).ToHaveAttributeAsync("aria-pressed", "true");
        await TabUntilFocused(page, "All");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(Button(page, "All")).ToHaveAttributeAsync("aria-pressed", "true");
    }

    [Fact]
    public async Task The_history_page_is_translated_in_the_pseudo_locale()
    {
        var page = await app.NewPageAsync();
        await page.GotoAsync("/history?locale=en-XA");
        var heading = page.GetByRole(AriaRole.Heading, new() { Level = 1 });
        await Assertions.Expect(heading).ToBeVisibleAsync();

        Assert.DoesNotContain("history", await heading.TextContentAsync());
        var body = await page.Locator("body").InnerTextAsync();
        Assert.DoesNotContain("Where he’s seen", body);
        Assert.DoesNotContain("The royal calendar", body);
    }

    [Fact]
    public async Task The_map_s_credit_links_are_told_from_the_text_beside_them_without_color()
    {
        // axe judges Leaflet's credit links only while no tile has loaded (after that their background "could not be
        // determined") and only where the text around them is longer than the links: the pseudo-locale, not English.
        var page = await app.NewPageAsync();
        await page.RouteAsync("https://tile.openstreetmap.org/**", _ => new TaskCompletionSource().Task);
        await page.GotoAsync("/history?locale=en-XA");
        await Assertions.Expect(page.Locator(".leaflet-control-attribution a")).ToHaveCountAsync(2);

        var result = await page.RunAxe(Wcag22AA);

        Assert.Empty(result.Violations.Select(v => v.Id));
        // Judged and passed, not skipped: without this the test passes whenever axe can't decide.
        Assert.Contains(result.Passes, rule => rule.Id == "link-in-text-block");
    }

    private static async Task<JsonElement> PostJson(IPage page, string url, object body)
    {
        var response = await page.APIRequest.PostAsync(url, new() { DataObject = body });
        Assert.True(response.Ok, $"{url} answered {response.Status}");
        return JsonDocument.Parse(await response.TextAsync()).RootElement;
    }

    private static async Task<int> CountSightingsAfterFreshLoad(IPage page)
    {
        await page.GotoAsync("/");
        await Assertions.Expect(Button(page, "I saw King")).ToBeVisibleAsync();
        return await page.GetByText("Seen by a neighbor").CountAsync();
    }

    [Fact]
    public async Task A_visitor_outside_the_US_sees_why_they_can_t_post_and_the_page_meets_WCAG_2_2_AA()
    {
        var page = await app.NewPageAsync();
        await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["X-Forwarded-For"] = "81.2.69.160" }); // GB in the test database

        await page.GotoAsync("/");

        await Assertions.Expect(page.GetByText("feedings and sightings can only be logged from the United States")).ToBeVisibleAsync();
        await Assertions.Expect(Button(page, "I fed King")).ToHaveCountAsync(0);
        await Assertions.Expect(Button(page, "I saw King")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "IP Geolocation by DB-IP" })).ToBeVisibleAsync();
        await AssertNoAxeViolations(page);
    }

    private static async Task TabUntilFocused(IPage page, string buttonName, int maxTabs = 20)
    {
        for (var i = 0; i < maxTabs; i++)
        {
            await page.Keyboard.PressAsync("Tab");
            var focused = await page.EvaluateAsync<string?>("() => document.activeElement?.textContent?.trim() ?? null");
            if (focused == buttonName) return;
        }
        Assert.Fail($"Could not reach \"{buttonName}\" by pressing Tab.");
    }
}
