using ArxCleaner.Core;

namespace ArxCleaner.Tests;

public class PlannerTests
{
    private const long GiB = ByteSize.GiB;

    [Fact]
    public void Picks_the_smallest_single_item_that_meets_the_goal()
    {
        var plan = Make.Plan([Make.Finding("a", 12 * GiB), Make.Finding("b", 8 * GiB)], 20 * GiB, GoalKind.ReachFree,
            session: Make.Session(Make.Volume(free: 12 * GiB)));
        Assert.Equal(8 * GiB, plan.RequiredBytes);
        Assert.All(plan.Proposals, p => Assert.Equal(["b"], p.Items.Select(i => i.Id)));
    }

    [Fact]
    public void Goal_already_met_selects_nothing()
    {
        var plan = Make.Plan([Make.Finding("a", GiB)], 5 * GiB, GoalKind.ReachFree);
        Assert.Equal(0, plan.RequiredBytes);
        Assert.All(plan.Proposals, p => Assert.Empty(p.Items));
    }

    [Fact]
    public void Final_free_goal_needs_known_free_space() =>
        Assert.Throws<InvalidOperationException>(() => Make.Plan([], GiB, GoalKind.ReachFree, session: Make.Session(Make.Volume(free: null))));

    [Fact]
    public void Strategies_rank_differently()
    {
        Finding[] findings = [Make.Finding("big-download", 10 * GiB, risk: Risk.Medium, network: NetworkNeed.Required), Make.Finding("local-1", 4 * GiB), Make.Finding("local-2", 5 * GiB)];
        var plan = Make.Plan(findings, 9 * GiB);
        Assert.Equal(["local-2", "local-1"], plan.For(PlanStrategy.LowestDisruption).Items.Select(i => i.Id));
        Assert.Equal(["local-2", "local-1"], plan.For(PlanStrategy.LeastRedownload).Items.Select(i => i.Id));
        Assert.Equal(["big-download"], plan.For(PlanStrategy.FewestActions).Items.Select(i => i.Id));
    }

    [Fact]
    public void Pruning_drops_items_a_later_pick_made_unnecessary()
    {
        // The low-risk item is chosen first but cannot reach the goal, and the next one covers it alone.
        var plan = Make.Plan([Make.Finding("small", GiB), Make.Finding("large", 10 * GiB, risk: Risk.Medium)], 10 * GiB);
        Assert.Equal(["large"], plan.For(PlanStrategy.LowestDisruption).Items.Select(i => i.Id));
    }

    [Fact]
    public void Nested_items_are_counted_once()
    {
        var plan = Make.Plan([Make.Finding("outer", 10, path: "/w/p/bin"), Make.Finding("inner", 6, path: "/w/p/bin/x/bin"), Make.Finding("sibling", 3, path: "/w/p/bin2")], 100);
        Assert.Equal(13, plan.EligibleBytes);
        Assert.Contains(plan.Excluded, e => e.FindingId == "inner" && e.Reasons.Single().Code == ExclusionCode.OverlapsAnotherItem);
    }

    [Fact]
    public void Shared_data_counts_only_when_every_name_is_selected_together()
    {
        var a = Make.Finding("a", 0) with { SharedFiles = [new SharedFile("1:1", 100, 2, 1)] };
        var b = Make.Finding("b", 0) with { SharedFiles = [new SharedFile("1:1", 100, 2, 1)] };
        var together = Assert.Single(Make.Plan([a, b], 50).Eligible);
        Assert.Equal(100, together.PotentialBytes);
        Assert.Equal(["a", "b"], together.FindingIds);

        var alone = Make.Plan([a], 50);
        Assert.Empty(alone.Eligible);
        Assert.Equal(ExclusionCode.SharedOutsideSelection, alone.Excluded.Single().Reasons.Single().Code);

        // If one half is protected, the other half releases nothing.
        Assert.Empty(Make.Plan([a, b], 50, pins: [new Pin("test:C", b.Path, Make.Now)]).Eligible);
    }

    [Fact]
    public void Unknown_space_contributes_zero()
    {
        var plan = Make.Plan([Make.Finding("a", 0) with { UncertainBytes = 50 * GiB }], GiB);
        Assert.Equal(0, plan.EligibleBytes);
        Assert.Equal(ExclusionCode.SpaceUnknown, plan.Excluded.Single().Reasons.Single().Code);
    }

    [Fact]
    public void Other_drives_never_count()
    {
        var plan = Make.Plan([Make.Finding("d", 30 * GiB, "D")], GiB, session: Make.Session(Make.Volume("C"), Make.Volume("D")));
        Assert.Empty(plan.Eligible);
        Assert.Contains(plan.Excluded.Single().Reasons, r => r.Code == ExclusionCode.OtherVolume);
    }

    /// <summary>Random disks, fixed seeds. Checks promises that must hold whatever the heuristic does.</summary>
    [Fact]
    public void Invariants_hold_on_random_inputs()
    {
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            var findings = Enumerable.Range(0, random.Next(0, 25)).Select(i =>
            {
                var finding = Make.Finding($"f{i:00}", random.Next(0, 1000), random.Next(5) == 0 ? "D" : "C", (Risk)random.Next(3), (NetworkNeed)random.Next(3),
                    random.Next(6) == 0 && i > 0 ? $"/w/f{random.Next(i):00}/n{i}" : null);
                return random.Next(6) switch
                {
                    0 => finding with { Protections = [ExclusionCode.ContainsProtectedData] },
                    1 => finding with { LastActivity = Make.Now },
                    2 => finding with { SharedFiles = [new SharedFile($"1:{random.Next(3)}", 70, 2, 1)] },
                    _ => finding,
                };
            }).ToList();
            var pins = findings.Where(_ => random.Next(8) == 0).Select(f => new Pin("test:" + f.VolumeId, f.Path, Make.Now)).ToList();
            var policy = new Policy { Offline = random.Next(2) == 0 };
            var session = Make.Session(Make.Volume("C"), Make.Volume("D"));
            var goal = random.Next(0, 6000);
            var plan = Make.Plan(findings, goal, policy: policy, pins: pins, session: session);

            var byId = findings.ToDictionary(f => f.Id);
            var eligibleIds = plan.Eligible.SelectMany(i => i.FindingIds).ToList();
            Assert.Equal(findings.Select(f => f.Id).Order(), eligibleIds.Concat(plan.Excluded.Select(e => e.FindingId)).Order());
            foreach (var finding in eligibleIds.Select(id => byId[id]))
            {
                Assert.Empty(Make.Codes(finding, session.Volumes.Single(v => v.Id == finding.VolumeId), policy, [.. pins]));
                Assert.Equal("C", finding.VolumeId);
            }

            Assert.True(plan.EligibleBytes <= findings.Where(f => eligibleIds.Contains(f.Id)).Sum(f => f.ExclusiveBytes + f.SharedFiles.Sum(s => s.AllocatedBytes)));
            foreach (var proposal in plan.Proposals)
            {
                Assert.Equal(proposal.PotentialBytes, proposal.Items.Sum(i => i.PotentialBytes));
                Assert.Subset(plan.Eligible.Select(i => i.Id).ToHashSet(), proposal.Items.Select(i => i.Id).ToHashSet());
                Assert.Equal(Math.Max(0, goal - plan.EligibleBytes), proposal.ShortfallBytes);
                // Nothing in a successful proposal is redundant.
                if (proposal.ReachesGoal) Assert.All(proposal.Items, i => Assert.True(proposal.PotentialBytes - i.PotentialBytes < goal));
            }

            var shuffled = findings.OrderBy(_ => random.Next()).ToList();
            var again = Make.Plan(shuffled, goal, policy: policy, pins: pins, session: session);
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(plan), System.Text.Json.JsonSerializer.Serialize(again));
        }
    }
}

public class EligibilityTests
{
    [Fact]
    public void Baseline_finding_is_eligible() => Assert.Empty(Make.Codes(Make.Finding("a", 1)));

    [Theory]
    [InlineData(-1, true)]
    [InlineData(-29, true)]
    [InlineData(-31, false)]
    [InlineData(400, true)] // A clock error must not look like inactivity.
    public void Recent_or_future_activity_protects(int days, bool isProtected) =>
        Assert.Equal(isProtected, Make.Codes(Make.Finding("a", 1) with { LastActivity = Make.Now.AddDays(days) }).Contains(ExclusionCode.RecentActivity));

    [Fact]
    public void Missing_activity_protects() =>
        Assert.Contains(ExclusionCode.ActivityUnverifiable, Make.Codes(Make.Finding("a", 1) with { LastActivity = null }));

    [Theory]
    [InlineData(NetworkNeed.None, false)]
    [InlineData(NetworkNeed.Possible, true)]
    [InlineData(NetworkNeed.Required, true)]
    public void Offline_excludes_anything_that_might_download(NetworkNeed need, bool isProtected) =>
        Assert.Equal(isProtected, Make.Codes(Make.Finding("a", 1, network: need), policy: new Policy { Offline = true }).Contains(ExclusionCode.NeededOffline));

    [Fact]
    public void Volumes_that_can_share_blocks_are_excluded() =>
        Assert.Contains(ExclusionCode.UnsupportedVolume, Make.Codes(Make.Finding("a", 1), Make.Volume(estimates: false)));

    [Theory]
    [InlineData("/w/a", true)]            // the item
    [InlineData("/w", true)]              // a folder around it
    [InlineData("/w/a/deep/inside", true)] // something inside it
    [InlineData("/W/A", true)]            // protects too much rather than too little
    [InlineData("/w/ab", false)]          // a name that merely starts the same
    [InlineData("/x", false)]
    public void Pins_cover_ancestors_and_descendants(string pin, bool isProtected) =>
        Assert.Equal(isProtected, Make.Codes(Make.Finding("a", 1), null, null, new Pin("test:C", pin, Make.Now)).Contains(ExclusionCode.Pinned));

    [Fact]
    public void Pins_on_another_volume_do_not_apply() =>
        Assert.Empty(Make.Codes(Make.Finding("a", 1), null, null, new Pin("test:D", "/w/a", Make.Now)));

    [Fact]
    public void Pins_match_differently_composed_unicode() => Assert.True(PathScope.PinCovers("/w/caf\u00e9", "/w/cafe\u0301/bin"));

    [Fact]
    public void Every_exclusion_has_wording()
    {
        foreach (var code in Enum.GetValues<ExclusionCode>())
            Assert.NotEmpty(Exclusions.Describe(code, Make.Finding("a", 1), new Policy(), Make.Now).Explanation);
        foreach (var code in Enum.GetValues<ScanIssueCode>()) Assert.NotEmpty(Narrator.IssueName(code));
        foreach (var category in Enum.GetValues<FindingCategory>()) Assert.NotEmpty(Narrator.CategoryName(category));
    }
}

public class ByteSizeTests
{
    [Theory]
    [InlineData("20GiB", 20 * ByteSize.GiB)]
    [InlineData("20 gib", 20 * ByteSize.GiB)]
    [InlineData("1.5 TiB", ByteSize.TiB + ByteSize.TiB / 2)]
    [InlineData("20GB", 20_000_000_000)]
    [InlineData("123", 123)]
    [InlineData("7b", 7)]
    public void Parses(string text, long expected)
    {
        Assert.True(ByteSize.TryParse(text, out var bytes));
        Assert.Equal(expected, bytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("GiB")]
    [InlineData("-1GiB")]
    [InlineData("1,5GiB")]
    [InlineData("1e9")]
    [InlineData("99999999999TiB")]
    [InlineData("20 GiB please")]
    public void Rejects(string text) => Assert.False(ByteSize.TryParse(text, out _));

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(20 * ByteSize.GiB, "20 GiB")]
    [InlineData(20 * ByteSize.GiB - 1, "19.99 GiB")] // never rounds an estimate up
    [InlineData(-ByteSize.KiB, "-1 KiB")]
    public void Formats(long bytes, string expected) => Assert.Equal(expected, ByteSize.Format(bytes));
}
