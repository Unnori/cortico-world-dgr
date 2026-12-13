using System;
using System.Collections.Generic;
using System.Linq;
using Dgr.Solver.Engine;
using Dgr.Solver.Model;
using Dgr.Solver.Rules;

namespace Dgr.Solver.Probability
{
    public sealed record PosteriorAnalysis(
        IReadOnlyList<CupPosterior> CupPosteriors,
        IReadOnlyList<int> UnobservedBaseProofs,
        IReadOnlyList<string> Warnings
    );

    /// <summary>
    /// Perspective-filtered exact multiset posterior calculator.
    /// Never leaks hidden cup degrees across seats or across stale CupOrderEpoch values.
    /// Respects per-cup Demon's Blessing multipliers, Water (-3), Demon's Decree, and Last Call.
    /// </summary>
    public static class PosteriorCalculator
    {
        public static PosteriorAnalysis Compute(
            TableState state,
            Seat observer,
            int proofMultiplier,
            RuleConfig config)
        {
            var warnings = new List<string>();
            SeatState selfSeat = state.GetSeat(observer);
            SeatState oppSeat = state.GetSeat(observer.Opponent());
            bool demonsDecree = state.HasActiveFemmeRule("demons_decree");
            bool lastCall = state.HasActiveFemmeRule("last_call");

            var unobserved = new List<int>(state.RemainingPool.Count);
            foreach (BottleSpec bottle in state.RemainingPool)
            {
                unobserved.Add(bottle.BaseProof);
            }

            var explicitKnownBySlot = new Dictionary<int, int>();
            int unknownCupCount = 0;

            foreach (CupSlot cup in state.Cups)
            {
                if (cup.Consumed && cup.SlotIndex != state.PendingGlassSlot) continue;

                int? knownBase = cup.GetKnownBaseProofFor(observer, state.CupOrderEpoch);
                if (knownBase.HasValue)
                {
                    explicitKnownBySlot[cup.SlotIndex] = knownBase.Value;
                    if (!RemoveOne(unobserved, knownBase.Value))
                    {
                        warnings.Add($"pool_mismatch_known_proof:{knownBase.Value}@cup_{cup.SlotIndex}");
                    }
                }
                else
                {
                    unknownCupCount++;
                }
            }

            if (unknownCupCount > 0 && unobserved.Count != unknownCupCount)
            {
                warnings.Add($"pool_count_mismatch:unobserved={unobserved.Count},unknownCups={unknownCupCount}");
            }

            var unknownBaseDist = BuildDistribution(unobserved);
            int? deducedUniqueBase = unknownBaseDist.Count == 1 ? unknownBaseDist.Keys.First() : (int?)null;

            var posteriors = new List<CupPosterior>(state.Cups.Count);
            foreach (CupSlot cup in state.Cups)
            {
                if (cup.Consumed)
                {
                    int? selected = cup.GetKnownBaseProofFor(observer, state.CupOrderEpoch);
                    posteriors.Add(new CupPosterior(
                        SlotIndex: cup.SlotIndex,
                        Consumed: true,
                        KnownBaseProof: selected,
                        KnownEffectiveProof: selected.HasValue
                            ? TableMath.ComputeEffectiveProof(selected.Value, proofMultiplier, cup.SafeMultiplier, cup.CupProofOffset, config.AllowNegativeCupDelta)
                            : (int?)null,
                        ExpectedEffectiveProof: 0.0,
                        BustProbIfSelfDrinks: 0.0,
                        BustProbIfOppDrinks: 0.0,
                        ProofDistribution: new Dictionary<int, double>(),
                        KnowledgeSource: selected.HasValue ? CupKnowledgeSource.Revealed : CupKnowledgeSource.Unknown
                    ));
                    continue;
                }

                if (explicitKnownBySlot.TryGetValue(cup.SlotIndex, out int knownBase))
                {
                    int eff = TableMath.ComputeEffectiveProof(knownBase, proofMultiplier, cup.SafeMultiplier, cup.CupProofOffset, config.AllowNegativeCupDelta);
                    posteriors.Add(BuildCertainPosterior(cup.SlotIndex, knownBase, eff, selfSeat, oppSeat, state, demonsDecree, lastCall, CupKnowledgeSource.Revealed));
                    continue;
                }

                if (deducedUniqueBase.HasValue)
                {
                    int eff = TableMath.ComputeEffectiveProof(deducedUniqueBase.Value, proofMultiplier, cup.SafeMultiplier, cup.CupProofOffset, config.AllowNegativeCupDelta);
                    posteriors.Add(BuildCertainPosterior(cup.SlotIndex, deducedUniqueBase.Value, eff, selfSeat, oppSeat, state, demonsDecree, lastCall, CupKnowledgeSource.Deduced));
                    continue;
                }

                var effDist = new Dictionary<int, double>();
                double expectedEff = 0.0;
                double selfBust = 0.0;
                double oppBust = 0.0;

                foreach (KeyValuePair<int, double> kv in unknownBaseDist)
                {
                    int eff = TableMath.ComputeEffectiveProof(kv.Key, proofMultiplier, cup.SafeMultiplier, cup.CupProofOffset, config.AllowNegativeCupDelta);
                    if (effDist.TryGetValue(eff, out double existing))
                    {
                        effDist[eff] = existing + kv.Value;
                    }
                    else
                    {
                        effDist[eff] = kv.Value;
                    }

                    expectedEff += eff * kv.Value;
                    TableMath.ApplyDrinkDelta(selfSeat, eff, demonsDecree && selfSeat.Seat == Seat.Femme, lastCall, state.OverkillMargin, state.LethalCondition, out bool sb, out _);
                    if (sb) selfBust += kv.Value;

                    TableMath.ApplyDrinkDelta(oppSeat, eff, demonsDecree && oppSeat.Seat == Seat.Femme, lastCall, state.OverkillMargin, state.LethalCondition, out bool ob, out _);
                    if (ob) oppBust += kv.Value;
                }

                posteriors.Add(new CupPosterior(
                    SlotIndex: cup.SlotIndex,
                    Consumed: false,
                    KnownBaseProof: null,
                    KnownEffectiveProof: null,
                    ExpectedEffectiveProof: Math.Round(expectedEff, 4),
                    BustProbIfSelfDrinks: Math.Round(selfBust, 6),
                    BustProbIfOppDrinks: Math.Round(oppBust, 6),
                    ProofDistribution: effDist,
                    KnowledgeSource: CupKnowledgeSource.Unknown
                ));
            }

            if (state.PendingGlassSlot.HasValue || (state.ForcedDrinksRemaining > 1 && state.UnconsumedCupCount > 1))
            {
                for (int i = 0; i < posteriors.Count; i++)
                {
                    CupPosterior cp = posteriors[i];
                    if (cp.Consumed) continue;
                    double selfRisk = 0, oppRisk = 0;
                    if (state.PendingGlassSlot.HasValue)
                    {
                        foreach (var draw in SettlementDraws(state, observer, state.Cups[i], proofMultiplier, config))
                        {
                            bool Busts(SeatState seat)
                            {
                                bool invert = demonsDecree && seat.Seat == Seat.Femme;
                                TableMath.ApplyDrinkDelta(seat, draw.Proof, invert, lastCall, state.OverkillMargin,
                                    state.LethalCondition, out bool bust, out _,
                                    TableMath.PerGlassDelta(seat, draw.FirstProof, invert));
                                return bust;
                            }
                            if (Busts(selfSeat)) selfRisk += draw.Probability;
                            if (Busts(oppSeat)) oppRisk += draw.Probability;
                        }
                    }
                    posteriors[i] = cp with { BustProbIfSelfDrinks = selfRisk, BustProbIfOppDrinks = oppRisk };
                }
            }
            return new PosteriorAnalysis(posteriors, unobserved, warnings);
        }

        // Lazy enumeration of compatible permutations. A hidden slot is sampled only on
        // observation/settlement, with multiplicities and without replacement.
        public static Dictionary<int, double> DrawDistribution(TableState state, Seat observer, int slot)
        {
            var target = state.Cups.FirstOrDefault(c => c.SlotIndex == slot);
            if (target == null || (target.Consumed && slot != state.PendingGlassSlot)) return new();
            if (target.GetKnownBaseProofFor(observer, state.CupOrderEpoch) is int certain)
                return new() { [certain] = 1.0 };
            var unknown = state.RemainingPool.Select(b => b.BaseProof).ToList();
            foreach (CupSlot cup in state.Cups)
            {
                if (cup.Consumed && cup.SlotIndex != state.PendingGlassSlot) continue;
                if (cup.GetKnownBaseProofFor(observer, state.CupOrderEpoch) is not int proof) continue;
                unknown.Remove(proof);
            }
            return BuildDistribution(unknown);
        }

        internal readonly record struct DrinkDraw(int BaseProof, int Proof, int? FirstBase, int FirstProof, double Probability);

        internal static IEnumerable<DrinkDraw> SettlementDraws(
            TableState state, Seat observer, CupSlot target, int multiplier, RuleConfig rules)
        {
            int Effective(CupSlot cup, int proof) => TableMath.ComputeEffectiveProof(
                proof, multiplier, cup.SafeMultiplier, cup.CupProofOffset, rules.AllowNegativeCupDelta);
            if (state.PendingGlassSlot is not int firstSlot)
            {
                if (target.GetKnownBaseProofFor(observer, state.CupOrderEpoch) is int known)
                {
                    yield return new(known, Effective(target, known), null, 0, 1);
                    yield break;
                }
                foreach (var (proof, chance) in DrawDistribution(state, observer, target.SlotIndex))
                    yield return new(proof, Effective(target, proof), null, 0, chance);
                yield break;
            }
            CupSlot first = state.Cups.First(c => c.SlotIndex == firstSlot);
            if (first.GetKnownBaseProofFor(observer, state.CupOrderEpoch) is int firstKnown)
            {
                foreach (var (b, q) in DrawDistribution(state, observer, target.SlotIndex))
                    yield return new(b, Effective(target, b), firstKnown, Effective(first, firstKnown), q);
                yield break;
            }
            foreach (var (a, p) in DrawDistribution(state, observer, firstSlot))
            {
                TableState remaining = state with
                {
                    PendingGlassSlot = null,
                    RemainingPool = RemoveOneBottleByBaseProof(state.RemainingPool, a)
                };
                foreach (var (b, q) in DrawDistribution(remaining, observer, target.SlotIndex))
                    yield return new(b, Effective(target, b), a, Effective(first, a), p * q);
            }
        }

        public static Dictionary<int, double> BuildDistribution(IReadOnlyList<int> baseProofs)
        {
            var dist = new Dictionary<int, double>();
            if (baseProofs.Count == 0) return dist;

            double inv = 1.0 / baseProofs.Count;
            foreach (int b in baseProofs)
            {
                if (dist.TryGetValue(b, out double cur))
                {
                    dist[b] = cur + inv;
                }
                else
                {
                    dist[b] = inv;
                }
            }
            return dist;
        }

        public static List<BottleSpec> RemoveOneBottleByBaseProof(IReadOnlyList<BottleSpec> pool, int baseProof)
        {
            var next = new List<BottleSpec>(Math.Max(0, pool.Count - 1));
            bool removed = false;
            foreach (BottleSpec b in pool)
            {
                if (!removed && b.BaseProof == baseProof)
                {
                    removed = true;
                    continue;
                }
                next.Add(b);
            }
            return next;
        }

        private static CupPosterior BuildCertainPosterior(
            int slotIndex,
            int knownBase,
            int eff,
            SeatState selfSeat,
            SeatState oppSeat,
            TableState state,
            bool demonsDecree,
            bool lastCall,
            CupKnowledgeSource knowledgeSource)
        {
            TableMath.ApplyDrinkDelta(selfSeat, eff, demonsDecree && selfSeat.Seat == Seat.Femme, lastCall, state.OverkillMargin, state.LethalCondition, out bool selfBust, out _);
            TableMath.ApplyDrinkDelta(oppSeat, eff, demonsDecree && oppSeat.Seat == Seat.Femme, lastCall, state.OverkillMargin, state.LethalCondition, out bool oppBust, out _);
            return new CupPosterior(
                SlotIndex: slotIndex,
                Consumed: false,
                KnownBaseProof: knownBase,
                KnownEffectiveProof: eff,
                ExpectedEffectiveProof: eff,
                BustProbIfSelfDrinks: selfBust ? 1.0 : 0.0,
                BustProbIfOppDrinks: oppBust ? 1.0 : 0.0,
                ProofDistribution: new Dictionary<int, double> { [eff] = 1.0 },
                KnowledgeSource: knowledgeSource
            );
        }

        private static bool RemoveOne(List<int> list, int value)
        {
            int idx = list.IndexOf(value);
            if (idx < 0) return false;
            list.RemoveAt(idx);
            return true;
        }
    }
}
