using System.Reflection;
using RotationSolver.Engine.Actions;
using RotationSolver.Engine.Data;
using RotationSolver.Rotations.Magical.BlackMage;

namespace FightSim;

/// <summary>Checks the actual BLM_Reborn selector/readiness/recovery hooks in modeled level-100 states.
/// The dispatch boundary itself is separately executed by BlmGcdAbilityBoundaryCheck.
/// This is not a native gauge, movement, timing, or receipt trace.</summary>
internal static class BlmGcdAbilityPolicyCheck
{
    private sealed class Rotation : BLM_Reborn
    {
        public bool Classify(IBaseAction action) => IsGcdNominatedAbility(action);
        public IAction? Recover(IBaseAction action) => TryRecoverGcdNominatedAbility(action, out var gcd) ? gcd : null;
    }

    public static void Run(Timeline timeline)
    {
        int count=0;
        void Check(bool actual,string name)
        {
            if (!actual) throw new InvalidOperationException(name);
            Console.WriteLine("PASS "+name);count++;
        }
        Rotation Reset(int element, float mp)
        {
            var fixture=timeline with
            {
                Duration=1000,
                Actors=[new("boss", 0x45A9u, "boss", [[0f,1000f]], [[0f,1f]], [[0f,100f,110f]], null)],
                PartyBuffs=[], PlayerDebuffs=[], EnemyDebuffs=[], LoggedCasts=[], EnemyCasts=[],
                PlayerTarget=[], PlayerPos=[[0f,100f,100f]], PlanWindows=[]
            };
            Game.Reset(fixture, new BlackMage(.2f,.2f,fixture),0);
            Game.Step(100f);
            Game.TtkOverride=500f;
            Game.Player.Statuses.Clear();
            BlackMage.Gauge.Element=element;BlackMage.Gauge.AstralSoul=0;
            BlackMage.Gauge.Polyglot=0;BlackMage.Gauge.UmbralHearts=0;BlackMage.Gauge.Paradox=false;
            typeof(BlackMage).GetProperty(nameof(BlackMage.Mp))!.SetValue(null,mp);
            return new Rotation();
        }
        var rotation=Reset(3,0f);
        var candidate=rotation.NextGcd() as IBaseAction;
        Check(candidate?.ID==Rotation.ManafontPvE.ID && !candidate.Info.IsRealGCD,"real BLM selector nominates Manafont through GCD at AF3 zero MP");
        Check(rotation.Classify(candidate!),"Manafont opt-in classifies as an ability");
        var recovery=rotation.Recover(candidate!) as IBaseAction;
        Check(recovery?.ID==Rotation.BlizzardIiiPvE.ID && recovery.Info.IsRealGCD,"same modeled AF3 state selects real native-checked B3 as fallback");
        BlackMage.Gauge.AstralSoul=6;
        Check(rotation.Recover(Rotation.ManafontPvE)==null,"pending Flare Star is not abandoned for B3");
        rotation=Reset(-3,10000f);
        BlackMage.Gauge.UmbralHearts=3;
        Game.Player.Statuses[StatusID.Firestarter]=999f;
        candidate=rotation.NextGcd() as IBaseAction;
        Check(candidate?.ID==Rotation.TransposePvE.ID && !candidate.Info.IsRealGCD,"real BLM selector nominates Transpose from full UI3 with Firestarter");
        Check(rotation.Classify(candidate!),"Transpose opt-in classifies as an ability");
        recovery=rotation.Recover(candidate!) as IBaseAction;
        Check(recovery?.ID==Rotation.FireIiiPvE.ID && recovery.Info.IsRealGCD,"same modeled UI3 state selects real F3");
        BlackMage.Gauge.Paradox=true;
        Check(rotation.Recover(Rotation.TransposePvE)==null,"pending Paradox prevents alternate fire entry");
        Check(!rotation.Classify(Rotation.FireIiiPvE),"normal spell stays a GCD");
        Console.WriteLine($"BLM actual selector policy: {count} passed");
    }
}
