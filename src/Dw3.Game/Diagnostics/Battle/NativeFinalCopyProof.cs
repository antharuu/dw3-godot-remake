using Dw3.Data;
using Dw3.Data.Battle;
using Dw3Production.Conversion;
using Dw3Production.Diagnostics.Field;
using Dw3Production.Presentation;
using Dw3Production.Simulation;
using Godot;
using BattleEnemy = Dw3Production.Simulation.BattleEnemy;
using TechData = Dw3Production.Simulation.TechData;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Exercises the copied final action through production host boundaries.</summary>
public partial class NativeFinalCopyProof : Node
{
    /// <inheritdoc/>
    public override void _Ready()
    {
        try
        {
            RunProof(this);
            GD.Print("NATIVE_FINAL_COPY PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"NATIVE_FINAL_COPY FAIL {error}");
            GetTree().Quit(1);
        }
    }

    /// <summary>Constructs the headless host from the supplied data pack.</summary>
    /// <param name="parent">Native scene parent for the renderer.</param>
    private static void RunProof(Node parent)
    {
        string root = System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_DATA") ?? throw new InvalidOperationException("pack root missing");
        using var loader = new BattleDataPackLoader(new DataPackReader(root));
        var techs = loader.LoadTechs().Techs.ToDictionary(pair => pair.Key, pair => BattleSetupFactory.ToTech(pair.Value));
        var mappings = loader.LoadFinalVisualMappings();
        var text = loader.LoadBattleText();
        var fighters = loader.LoadFighters();
        var encounters = loader.LoadEncounters();
        BattleEnemy?[] sourceEnemies = BattleSetupFactory.BuildEnemies(encounters, 0x144, fighters);
        int playerId = fighters.DigimonOrdered[0].Id;
        int first = (sourceEnemies[0] ?? throw new InvalidOperationException("first enemy missing")).Fighter;
        var middle = sourceEnemies[1] ?? throw new InvalidOperationException("second enemy missing");
        int second = middle.Fighter;
        var final = sourceEnemies[2] ?? throw new InvalidOperationException("final enemy missing");
        int last = final.Fighter;
        int specialTechnique = middle.Techs[1];
        var catalog = new BattleTextCatalog(text);
        var rawTechs = loader.LoadTechs();
        var pack = new DataPackReader(root);
        TechData? recorded = null;
        foreach (var partner in fighters.DigimonOrdered)
        {
            playerId = partner.Id;
            var playableTechs = BattleSetupFactory.PlayerTechniques(fighters, rawTechs, playerId, catalog);
            recorded = SelectTechnique(techs, loader, pack, playerId, playableTechs);
            if (recorded is not null)
            {
                break;
            }
        }

        if (recorded is null)
        {
            throw new InvalidOperationException("no eligible owned technique with prepared script and audio");
        }

        var rng = new BattleAttackProofRng(0);
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = CreatePlayerSeed(playerId);
        setup.Enemies[0] = new BattleEnemy { Fighter = first, Hp = 1 };
        setup.Enemies[1] = new BattleEnemy { Fighter = second, Hp = 80, Techs = [0, specialTechnique, 0] };
        bool natural = System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_NATURAL") == "1";
        BattleStats finalStats = NativeFinalCopyDrainAssertions.FixtureStats(recorded);

        setup.Enemies[2] = new BattleEnemy { Fighter = last, Hp = 10000, Mp = 9999, Strength = recorded.Effect == BattleTechniqueEffect.Drain ? 16 : 0, BaseStats = finalStats, Techs = natural ? final.Techs : [440, 440, 0], Actions = natural ? final.Actions : [new BattleTableAction(2, 0, 0)] };
        var state = BattleState.InitFighters(setup, playerId, rng);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        var flow = new BattleFlowController { Techs = techs, FinalVisuals = mappings, Text = new BattleTextCatalog(text) };
        flow.PlayerTechniques = [new BattleTechnique(recorded.Id, "probe", recorded)];
        flow.Start(state);
        using var renderer = new BattleRenderer(parent, root);
        renderer.BuildModels(loader.ModelPath(playerId), loader.ModelPath(first), "player", "enemy", first);
        PrepareArena(renderer, loader, encounters);
        renderer.SetOpeningCamera();
        var host = new GameHost(flow, text, new BattleItemsData([]), rng);
        host.ConfigureFinalEntranceProof(root, loader, renderer);
        try
        {
            RunSequence(host, flow, rng, recorded);
        }
        finally
        {
            host.Free();
        }
    }

    /// <summary>Creates a synthetic target with an observable attack-lowering delta.</summary>
    /// <param name="id">Player form from the pack.</param>
    /// <returns>Fixture player seed.</returns>
    private static PartnerSeed CreatePlayerSeed(int id)
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Attack] = 128;
        return new PartnerSeed { Id = id, Hp = 100, MaxHp = 100, Mp = 9999, MaxMp = 9999, Stats = stats };
    }

    /// <summary>Builds the pack-resolved encounter arena before starting playback.</summary>
    /// <param name="renderer">Native battle renderer.</param>
    /// <param name="loader">Prepared pack loader.</param>
    /// <param name="encounters">Extracted encounter tables.</param>
    private static void PrepareArena(BattleRenderer renderer, BattleDataPackLoader loader, EncounterData encounters)
    {
        int arena = BattleStageResolver.Resolve(encounters, 0x144);
        ProbeRequirement.Require(renderer.BuildStage(loader.StagePath(arena), arena), "encounter arena unavailable");
    }

    /// <summary>Selects an eligible decoded physical technique with an actual player script and mapped effect.</summary>
    /// <param name="techs">Decoded catalogue.</param>
    /// <param name="loader">Pack script source.</param>
    /// <param name="pack">Pack audio source.</param>
    /// <param name="playerId">Pack-selected partner model.</param>
    /// <param name="playableTechs">The partner's actual decoded menu pool.</param>
    /// <returns>Pack-derived candidate.</returns>
    private static TechData? SelectTechnique(Dictionary<int, TechData> techs, BattleDataPackLoader loader, DataPackReader pack, int playerId, IReadOnlyList<BattleTechnique> playableTechs)
    {
        var scripts = new PackActionScriptProvider(loader);
        var audio = BattleActionAudioLoader.Load(pack);
        int effect = int.TryParse(System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_EFFECT"), out int selected) ? selected : BattleTechniqueEffect.Paralysis;
        return techs.Values.FirstOrDefault(tech => playableTechs.Any(entry => entry.Id == tech.Id)
            && tech.Effect == effect
            && BattleFinalTechniqueRule.RecordableId(BattleSide.Player, tech) > 0
            && tech.Icon is (BattleConst.TechPhysical or BattleConst.TechMagic) && tech.Kind != 3 && tech.Power > 0 && tech.Accuracy > 0
            && tech.Script > 0
            && scripts.TryLoad(playerId, tech.Script) is { } script && SoundsExist(script, tech, audio, pack));
    }

    /// <summary>Checks that all selected script sounds have prepared pack resources.</summary>
    /// <param name="script">Decoded player script.</param>
    /// <param name="tech">Selected source technique.</param>
    /// <param name="audio">Available direct cues.</param>
    /// <param name="pack">Sequence cue source.</param>
    /// <returns>Whether all cues for the successful hit can be consumed.</returns>
    private static bool SoundsExist(BattleActionScript script, TechData tech, IReadOnlyDictionary<int, AudioProgramEntry> audio, DataPackReader pack)
    {
        foreach (var arguments in script.Commands.Where(command => command.Opcode == BattleActionOpcode.Sound).Select(command => command.Arguments))
        {
            int id = arguments[0] is 0x62 or 0x63 ? tech.ScriptSound : arguments[0];
            if (id != 0x5B && !audio.ContainsKey(id) && BattleSequenceAudioLoader.Load(pack, id) is null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Drives a real player technique and the final transition through host callbacks.</summary>
    /// <param name="host">Production host with native renderer.</param>
    /// <param name="flow">Prepared final battle.</param>
    /// <param name="rng">Deterministic stream.</param>
    /// <param name="recorded">Pack technique to use in phase four.</param>
    private static void RunSequence(GameHost host, BattleFlowController flow, IBattleRng rng, TechData recorded)
    {
        string catalogueBefore = System.Text.Json.JsonSerializer.Serialize(new[] { flow.Techs[440], flow.Techs[443], recorded });
        host.SetFinalConfirmForProof(() => null);
        ProbeRequirement.Require(flow.Choose(BattleCommand.Technique, recorded.Id, rng), "eligible technique refused");
        ProbeRequirement.Require(flow.State.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Player && hit.Landed && hit.TargetDefeated), "eligible technique was not lethal");
        IBattleTickHost tick = host;
        for (int i = 0; i < 1600 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            tick.TickActionSequence();
            host.PresentFinalForProof();
        }

        ProbeRequirement.Require(flow.FinalRecordedTechniqueId == recorded.Id, "host did not record actual technique");
        NativeFinalEntranceAssertions.CompleteKnockoutMessage(host, flow);
        ProbeRequirement.Require(NativeFinalEntranceAssertions.Drive(host, flow, 1, false), "second entrance failed");
        flow.EnemyAct(rng);
        NativeFinalEntranceAssertions.CompleteOneHpAnnouncement(host, flow);
        NativeFinalEntranceAssertions.CompleteOneHpScript(host, flow);
        NativeFinalEntranceAssertions.CompleteOneHpDamage(host, flow);
        ProbeRequirement.Require(NativeFinalEntranceAssertions.Drive(host, flow, 2, false), "final entrance failed");
        CompleteCopyMessage(host, flow, recorded);
        DriveCopiedEnemyAction(host, flow, rng, recorded);
        ProbeRequirement.Require(catalogueBefore == System.Text.Json.JsonSerializer.Serialize(new[] { flow.Techs[440], flow.Techs[443], recorded }), "catalogue changed since before transition");
        GD.Print($"NATIVE_FINAL_COPY entrance=pass action=pass catalogue=unchanged naturalTable={System.Environment.GetEnvironmentVariable("DW3_FINAL_PROBE_NATURAL") == "1"}");
    }

    /// <summary>Exercises the selected copied action through real flow and native playback.</summary>
    /// <param name="host">Native production host.</param>
    /// <param name="flow">Final flow after the copy announcement.</param>
    /// <param name="rng">Deterministic stream.</param>
    /// <param name="recorded">Recorded source technique.</param>
    private static void DriveCopiedEnemyAction(GameHost host, BattleFlowController flow, IBattleRng rng, TechData recorded)
    {
        var copy = flow.FinalCopiedTechnique ?? throw new InvalidOperationException("copy absent");
        var original = flow.Techs[440];
        var snapshot = original.Copy();
        ProbeRequirement.Require(copy.Id == 440 && copy.Effect == recorded.Effect, "copy lacks recorded effect");
        VerifyCopiedVisual(flow, recorded, copy, original);
        ProbeRequirement.Require(!ReferenceEquals(copy, original) && !ReferenceEquals(copy, flow.Techs[443]), "copy shares the catalogue");
        flow.PlayerBasicTech = flow.Techs[1].Copy();
        flow.PlayerBasicTech.Power = 1;
        host.SetFinalConfirmForProof(() => null);
        IBattleTickHost tick = host;
        AdvancePlayerTurns(host, flow, rng);

        ProbeRequirement.Require(flow.Phase == BattleFlowPhase.EnemyTurn, $"enemy turn not selected phase={flow.Phase}");
        var probeDecision = flow.State.DecideEnemyAction(new BattleAttackProofRng(0));
        GD.Print($"NATIVE_FINAL_COPY decision-none={probeDecision == EnemyDecision.None} selected-copy={probeDecision.TechId == 440} action-rows={flow.State.ActiveEnemyFighter?.Actions.Length}");
        var target = PrepareParalysisTarget(flow, copy);
        if (copy.Effect == BattleConst.TechEffectCritical)
        {
            NativeFinalCopyCriticalAssertions.Run(host, flow, (BattleAttackProofRng)rng, target);
            return;
        }

        if (copy.Effect == BattleTechniqueEffect.LowerAttack)
        {
            NativeFinalCopyLoweringAssertions.Run(host, flow, (BattleAttackProofRng)rng, target);
            return;
        }

        if (copy.Effect == BattleTechniqueEffect.Drain)
        {
            NativeFinalCopyDrainAssertions.Run(host, flow, (BattleAttackProofRng)rng, target);
            return;
        }

        if (copy.Effect == BattleTechniqueEffect.KnockOut)
        {
            NativeFinalCopyKnockOutAssertions.Run(host, flow, (BattleAttackProofRng)rng, target);
            return;
        }

        if (copy.Effect != BattleTechniqueEffect.Paralysis)
        {
            NativeFinalCopyStatusAssertions.Run(host, flow, (BattleAttackProofRng)rng, target, copy.Effect);
            return;
        }

        flow.EnemyAct(rng);
        var context = flow.PendingSequenceContext ?? throw new InvalidOperationException($"enemy sequence missing failure={flow.FinalActionFailure} preparation={flow.FinalNaturalPreparationFailure} effect={copy.Effect}");
        VerifyParalysisPrepared(context, target);
        ProbeRequirement.Require(flow.Phase == BattleFlowPhase.ActionSequence && context.HitEvents.Any(hit => hit.AttackerSide == BattleSide.Enemy), "enemy action did not resolve a hit and enter playback");
        ProbeRequirement.Require(context.AttackerSide == BattleSide.Enemy && context.ScriptEffect == copy.ScriptEffect && context.ScriptSound == copy.ScriptSound && context.ScriptStage == -1, "enemy did not capture copied selectors");
        ProbeRequirement.Require(original.Effect == snapshot.Effect && original.ScriptEffect == snapshot.ScriptEffect && original.ScriptSound == snapshot.ScriptSound, "shared catalogue changed");
        int drawStart = CancelAndScriptWake(host, flow, target, rng);
        for (int i = 0; i < 1600 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            tick.TickActionSequence();
            host.PresentFinalForProof();
        }

        ProbeRequirement.Require(flow.Phase != BattleFlowPhase.ActionSequence, "enemy copied action did not finish through host");
        VerifyParalysisApplied(flow, target);
        var observed = ((BattleAttackProofRng)rng).Draws.Skip(drawStart).ToArray();
        ProbeRequirement.Require(observed.SequenceEqual([101, 0]), $"wrong expiry/wake RNG order: [{string.Join(',', observed)}]");
        GD.Print("NATIVE_FINAL_COPY_CANCEL PASS state=unchanged resume=applied draws=[101,0] input=synthetic");
    }

    /// <summary>Checks mapped visuals or the unchanged base when the effect has no mapping.</summary>
    /// <param name="flow">Current flow.</param>
    /// <param name="recorded">Recorded technique.</param>
    /// <param name="copy">Detached copied action.</param>
    /// <param name="original">Unchanged base action.</param>
    private static void VerifyCopiedVisual(BattleFlowController flow, TechData recorded, TechData copy, TechData original)
    {
        if (flow.FinalVisuals?.Effects.TryGetValue(recorded.Effect, out var map) == true)
        {
            ProbeRequirement.Require(copy.ScriptEffect == map.ScriptEffect && copy.ScriptSound == map.ScriptSound && copy.ScriptStage == 0, "enemy did not use loaded effect mapping");
            return;
        }

        ProbeRequirement.Require(copy.ScriptEffect == original.ScriptEffect && copy.ScriptSound == original.ScriptSound && copy.ScriptStage == original.ScriptStage, "enemy did not retain base visual");
    }

    /// <summary>Advances the player to a selected enemy turn using synthetic actions.</summary>
    /// <param name="host">Native host.</param>
    /// <param name="flow">Current flow.</param>
    /// <param name="rng">Action stream.</param>
    private static void AdvancePlayerTurns(GameHost host, BattleFlowController flow, IBattleRng rng)
    {
        for (int turn = 0; turn < 4 && flow.Phase == BattleFlowPhase.PlayerCommand; turn++)
        {
            ProbeRequirement.Require(flow.Choose(BattleCommand.Attack, 0, rng), "player pass attack refused");
            for (int i = 0; i < 1600 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
            {
                ((IBattleTickHost)host).TickActionSequence();
                host.PresentFinalForProof();
            }
        }
    }

    /// <summary>Cancels a started script and supplies distinct expiry and wake draws for retry.</summary>
    /// <param name="host">Production host.</param>
    /// <param name="flow">Pending copied action.</param>
    /// <param name="target">Prepared synthetic target.</param>
    /// <param name="rng">Action's retained stream.</param>
    /// <returns>Draw index at cancellation.</returns>
    private static int CancelAndScriptWake(GameHost host, BattleFlowController flow, BattleFighter target, IBattleRng rng)
    {
        var stream = (BattleAttackProofRng)rng;
        var queue = flow.State.GetTechniqueScheduler();
        var stamp = queue.CaptureStamp();
        int draws = stream.Count;
        ((IBattleTickHost)host).TickActionSequence();
        host.PresentFinalForProof();
        host.CancelFinalActionForProof();
        ProbeRequirement.Require(
            target.Hp == 1000000 && (target.Flags & FighterFlags.Asleep) != 0
            && (target.Flags & FighterFlags.Paralyzed) == 0 && queue.MatchesStamp(stamp) && stream.Count == draws,
            "cancelled playback changed target, queue, or RNG");
        stream.Enqueue(101, 0);
        return draws;
    }

    /// <summary>Installs a living synthetic target for the copied-status boundary.</summary>
    /// <param name="flow">Current battle flow.</param>
    /// <param name="copy">Recorded copied technique.</param>
    /// <returns>Target retained across playback.</returns>
    private static BattleFighter PrepareParalysisTarget(BattleFlowController flow, TechData copy)
    {
        var target = flow.State.ActivePlayerFighter ?? throw new InvalidOperationException("player unavailable");
        target.MaxHp = 1000000;
        target.Hp = target.MaxHp;
        ProbeRequirement.Require((target.Flags & FighterFlags.Paralyzed) == 0, "player was already paralyzed");
        if (copy.Effect != BattleTechniqueEffect.Paralysis)
        {
            return target;
        }

        target.Flags |= FighterFlags.Asleep;
        target.Sleep = 0;
        flow.State.GetTechniqueScheduler().EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, flow.State.ActivePlayer, 1000000000);
        return target;
    }

    /// <summary>Checks the status decision was frozen before changing the target.</summary>
    /// <param name="context">Prepared sequence.</param>
    /// <param name="target">Synthetic target.</param>
    private static void VerifyParalysisPrepared(ActionSequenceContext context, BattleFighter target)
    {
        var hit = context.HitEvents.Single();
        ProbeRequirement.Require(hit.Landed && !hit.TargetDefeated && hit.StatusStrength > 0, "copied paralysis decision did not succeed on a surviving target");
        ProbeRequirement.Require(target.Hp == 1000000 && (target.Flags & FighterFlags.Paralyzed) == 0, "copied paralysis committed before playback");
        ProbeRequirement.Require((target.Flags & FighterFlags.Asleep) != 0, "player woke before playback");
    }

    /// <summary>Checks the committed status and its pending expiry after playback.</summary>
    /// <param name="flow">Current battle flow.</param>
    /// <param name="target">Synthetic target.</param>
    private static void VerifyParalysisApplied(BattleFlowController flow, BattleFighter target)
    {
        ProbeRequirement.Require(target.Hp <= 1000000 && (target.Flags & FighterFlags.Paralyzed) != 0, $"copied paralysis not applied after playback hp={target.Hp} flags={target.Flags} phase={flow.Phase} result={flow.Outcome}");
        var queue = flow.State.GetTechniqueScheduler().CaptureStamp();
        var expiry = queue.Events.Single(item => item is { Kind: BattleScheduledEventKind.ParalysisEnd, Side: BattleSide.Player })
            ?? throw new InvalidOperationException("paralysis expiry unavailable");
        var attacker = flow.State.ActiveEnemyFighter ?? throw new InvalidOperationException("enemy unavailable");
        int rawDelay = 3101 + ((target.Stats.Stats[BattleStat.Spirit] + target.Paralysis) * 8)
            - ((attacker.Stats.Resist[Resist.Paralysis] + attacker.Stats.Resist[4]) * 8);
        int expectedDelay = Math.Max(1000, rawDelay);
        ProbeRequirement.Require(expiry.Delay == expectedDelay, $"wrong paralysis expiry actual={expiry.Delay} expected={expectedDelay}");
        ProbeRequirement.Require((target.Flags & FighterFlags.Asleep) == 0, "player failed to wake after playback");
        ProbeRequirement.Require(!queue.Events.Any(item => item is { Kind: BattleScheduledEventKind.SleepEnd, Side: BattleSide.Player }), "sleep expiry not removed on wake");
        GD.Print("NATIVE_FINAL_COPY_STATUS PASS pre=asleep post=paralyzed-awake expiry=present hp=synthetic");
    }

    /// <summary>Verifies the actual Host waits for confirmation of the copied technique name.</summary>
    /// <param name="host">Production host.</param>
    /// <param name="flow">Pending final flow.</param>
    /// <param name="recorded">Pack-derived source technique.</param>
    private static void CompleteCopyMessage(GameHost host, BattleFlowController flow, TechData recorded)
    {
        bool confirm = false;
        host.SetFinalConfirmForProof(() => confirm);
        IBattleTickHost tick = host;
        for (int i = 0; i < 30; i++)
        {
            tick.TickActorTransition();
        }

        BattleView view = host.FinalViewForProof() ?? throw new InvalidOperationException("host view absent");
        ProbeRequirement.Require(flow.FinalPresentation == BattleFinalPresentation.CopyAnnouncement && view.MessageVisible && view.MessageArrow, "copy message missing or did not wait");
        BattleTextLine line = view.MessageText ?? throw new InvalidOperationException("copy message text missing");
        BattleTextLine second = line.Second ?? throw new InvalidOperationException("copy message second line missing");
        BattleTextCatalog text = flow.Text ?? throw new InvalidOperationException("copy text catalogue missing");
        ProbeRequirement.Require(line.Tokens.SequenceEqual(text.MenuEntry(0x8C).Tokens), "wrong copy announcement first line");
        ProbeRequirement.Require(second.Tokens.SequenceEqual(text.MenuEntry(9).Tokens), "wrong copy announcement second line");
        ProbeRequirement.Require(second.Substitutions.Count == 1 && second.Substitutions[0].SequenceEqual(text.Technique(recorded.Id).Tokens), "wrong copied technique substitution");
        GD.Print("NATIVE_FINAL_COPY_MESSAGE PASS template=pack substitution=pack confirm=synthetic");
        confirm = true;
        tick.TickActorTransition();
        ProbeRequirement.Require(flow.FinalPresentation == BattleFinalPresentation.None, "copy message not acknowledged");
    }
}
