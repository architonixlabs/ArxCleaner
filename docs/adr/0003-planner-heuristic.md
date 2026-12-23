# 0003 · How a plan is chosen

**Status:** accepted, 2026-12-22

**Decision.** Protections run first and produce the eligible items. The planner then:

1. removes items inside other items, and joins items that hold the only names of the same data;
2. sorts them into tiers for the chosen strategy;
3. takes the largest item until one can finish the job, then takes the smallest that does;
4. drops any item the plan no longer needs, most disruptive first.

| Strategy | Tiers |
|---|---|
| Lowest disruption | Risk, then need for the internet |
| Least re-download | Nothing to download first, then smallest size |
| Fewest actions | None, so largest first |

Ties are broken by item ID. The same scan, pins and goal always give the same plan.

**Why.** People can follow it, it runs in O(n log n), and it cannot stall on a large disk.

**Limits**

- It does not promise the mathematically smallest selection. For a goal of 10 with items of 7, 6 and 4, it picks 7 and 4 and not 6 and 4.
- “Least re-download” uses size on disk, because the download size is unknown.
- It does not know that two projects are related.

**Considered.** An exact knapsack solver gives slightly tighter totals, but it is harder to explain and its running time is harder to bound.
