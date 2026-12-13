import { afterEach, describe, expect, it } from 'vitest';
import { DgrSolverCliClient } from '../src/solver-cli.ts';

describe('Dgr.Solver.Cli standalone stdio pipeline (v1.0.0 verified rulebook)', () => {
  const clients: DgrSolverCliClient[] = [];

  afterEach(async () => {
    for (const c of clients.splice(0)) {
      await c.stop();
    }
  });

  it('responds to ping and catalog with all 12 drinks, 12 tricks, and 18 Femme rules', async () => {
    const client = new DgrSolverCliClient({ requestTimeoutMs: 10_000 });
    clients.push(client);

    const pong = await client.ping();
    expect(pong.ok).toBe(true);
    expect(pong.tricks).toContain('check');
    expect(pong.tricks).toContain('cool_off');
    expect(pong.tricks).toContain('pukey_kiss');
    expect(pong.tricks).toContain('inspect'); // legacy alias
    expect(pong.tricks).toContain('stab_hand'); // legacy alias
    expect(pong.femmeRules).toContain('triple');
    expect(pong.femmeRules).toContain('last_call');
    expect(pong.femmeRules).toContain('demons_decree');

    const cat = await client.catalog();
    expect(cat.ok).toBe(true);
    expect(cat.drinks.length).toBe(12);
    expect(cat.tricks.length).toBe(12);
    expect(cat.femmeRules.length).toBe(18);
  });

  it('preserves an unsettled pair, progression cap and controlled coin intent across stdio', async () => {
    const client = new DgrSolverCliClient({ requestTimeoutMs: 10_000 });
    clients.push(client);
    const state = {
      player: { drunk: 27, capacity: { levelBase: 32, persistentDelta: -7, roundSoul: 5 } },
      femme: { drunk: 28, cap: 36 },
      remainingPool: [5, -3, 1],
      cups: [5, -3, 1].map((publicKnownBaseProof) => ({ publicKnownBaseProof })),
    };
    const pair = await client.solve({ state: { ...state, pendingGlassSlot: 0 } });
    expect(pair.rankedCandidates.map(c => [c.actionId, c.expectedSelfDrunkDelta, c.immediateBustProb]))
      .toEqual([['drink:cup_1', 2, 0], ['drink:cup_2', 6, 1]]);
    const aimed = await client.solve({
      state: { ...state, player: { ...state.player, tricks: ['heaven_or_hell'] }, tricksUsedThisTurn: 5 },
      rules: { coinAimSuccess: 0.95 },
      budget: { topK: 10, maxTimeMs: 500 },
    });
    const coin = aimed.rankedCandidates.filter(c => c.actionId.startsWith('trick:heaven_or_hell#'));
    expect(coin).toHaveLength(2);
    expect(coin.every(c => !c.actionId.endsWith('@cup_1') && c.coinWantFront && c.coinAimSuccess === 0.95)).toBe(true);
  });

  it('solves shorthand Round 4 Turn 6 exact board, Pukey Kiss lethal turnaround, and validates decisions', async () => {
    const client = new DgrSolverCliClient({ requestTimeoutMs: 10_000 });
    clients.push(client);

    const report = await client.solve({
      actingSeat: 'femme',
      state: {
        round: 4,
        turn: 6,
        phase: 'trick_and_drink',
        currentActor: 'femme',
        player: { drunk: 32, cap: 33, coins: 210 },
        femme: { drunk: 41, cap: 45, coins: -1 },
        activeRule: 'triple',
        remainingPool: [5, 1, 1],
        cups: 3,
      },
    });

    expect(report.actingSeat).toBe('femme');
    expect(report.rankedCandidates.length).toBe(3);
    expect(report.rankedCandidates[0]!.winProb).toBeCloseTo(2 / 3, 2);
    expect(report.rankedCandidates[0]!.immediateBustProb).toBeCloseTo(1 / 3, 2);
    expect(report.cupPosteriors.length).toBe(3);
    expect(report.cupPosteriors[0]!.expectedProof).toBeCloseTo(7, 3);
    expect(report.cupPosteriors[0]!.femmeBustProb).toBeCloseTo(1 / 3, 2);
    expect(report.cupPosteriors[0]!.playerBustProb).toBeCloseTo(1, 3);

    // Verified v1.0.0 Pukey Kiss rule: player at 12/15 (threshold Cap-3 = 12 at Lv.2), facing two 9-proof cups
    const kissReport = await client.solve({
      actingSeat: 'player',
      state: {
        round: 2,
        turn: 5,
        phase: 'trick_and_drink',
        currentActor: 'player',
        player: {
          drunk: 12,
          cap: 15,
          coins: 100,
          tricks: [
            {
              instanceId: 'pk1',
              ruleId: 'pukey_kiss',
              name: '吐酒之吻',
              level: 2,
              coinCost: 0,
              usable: true,
            },
          ],
        },
        femme: { drunk: 10, cap: 15, coins: -1 },
        activeRule: 'none',
        remainingPool: [9, 9],
        cups: [
          { slot: 0, consumed: false, knownBaseProof: 9 },
          { slot: 1, consumed: false, knownBaseProof: 9 },
        ],
      },
    });
    expect(kissReport.rankedCandidates[0]!.actionId).toBe('trick:pukey_kiss#pk1');
    expect(kissReport.rankedCandidates[0]!.winProb).toBeGreaterThan(0.95);

    const validated = await client.validate({
      turnToken: 'r4_t6',
      expectedTurnToken: 'r4_t6',
      actionId: 'hallucinated_shotgun',
      legalActionIds: ['drink:cup_0', 'drink:cup_1'],
      emotionTag: 'unknown_mood',
      line: '非法动作台词',
      fallbackActionId: 'drink:cup_0',
    });
    expect(validated.fallbackUsed).toBe(true);
    expect(validated.executedActionId).toBe('drink:cup_0');
    expect(validated.emotionTag).toBe('neutral');
    expect(validated.line).toBe('');
  });
});
