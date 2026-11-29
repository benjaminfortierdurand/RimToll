using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimToll.Jobs
{
	public class JobDriver_Kamikaze : JobDriver
	{
		public const float BlastRadius = 2.9f;
		public const float WarheadRadius = 11.9f;
		public const string BombPackDef = "VFED_Apparel_BombPack";
		public const int WindupTicks = 150;
		private const float TriggerDistance = 1.5f;
		private const int FalloutMinTicks = 120000;
		private const int FalloutMaxTicks = 180000;
		private const int GlowInterval = 6;
		private const float GlowStart = 1.5f;
		private const float GlowEnd = 10f;

		private static readonly Color CryColor = new Color(1f, 0.82f, 0.35f);

		private bool Warhead => RimTollDefOf.RimToll_Warhead != null && pawn.health != null
			&& pawn.health.hediffSet.HasHediff(RimTollDefOf.RimToll_Warhead);

		public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

		public override bool IsContinuation(Job j) => j.GetTarget(TargetIndex.A) == job.GetTarget(TargetIndex.A);

		protected override IEnumerable<Toil> MakeNewToils()
		{
			this.FailOnDespawnedOrNull(TargetIndex.A);
			Toil run = Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
			run.tickAction = delegate
			{
				Thing target = job.GetTarget(TargetIndex.A).Thing;
				if (target != null && target.Spawned && pawn.Position.InHorDistOf(target.Position, TriggerDistance))
				{
					ReadyForNextToil();
				}
			};
			yield return run;
			if (Warhead) yield return Windup();
			Toil blast = ToilMaker.MakeToil("Blast");
			blast.initAction = Detonate;
			blast.defaultCompleteMode = ToilCompleteMode.Instant;
			yield return blast;
		}

		private Toil Windup()
		{
			Toil toil = ToilMaker.MakeToil("Windup");
			toil.initAction = delegate
			{
				pawn.pather.StopDead();
				MoteMaker.ThrowText(pawn.DrawPos + new Vector3(0f, 0f, 0.9f), pawn.Map,
					"RimToll.WarheadCry".Translate(), CryColor, 2.5f);
			};
			toil.tickAction = delegate
			{
				int elapsed = WindupTicks - ticksLeftThisToil;
				if (elapsed % GlowInterval != 0) return;
				float size = Mathf.Lerp(GlowStart, GlowEnd, (float)elapsed / WindupTicks);
				FleckMaker.ThrowLightningGlow(pawn.DrawPos, pawn.Map, size);
			};
			toil.defaultCompleteMode = ToilCompleteMode.Delay;
			toil.defaultDuration = WindupTicks;
			return toil;
		}

		private void Detonate()
		{
			Map map = pawn.Map;
			if (map == null) return;
			if (Warhead)
			{
				List<Apparel> worn = pawn.apparel?.WornApparel;
				if (worn != null)
				{
					for (int i = worn.Count - 1; i >= 0; i--)
					{
						if (worn[i].def.defName == BombPackDef) worn[i].Destroy();
					}
				}
				DamageDef super = DefDatabase<DamageDef>.GetNamedSilentFail("BombSuper") ?? DamageDefOf.Bomb;
				GenExplosion.DoExplosion(pawn.Position, map, WarheadRadius, super, pawn);
				GameConditionDef fallout = GameConditionDefOf.ToxicFallout;
				if (fallout != null && !map.gameConditionManager.ConditionIsActive(fallout))
				{
					int duration = Rand.RangeInclusive(FalloutMinTicks, FalloutMaxTicks);
					map.gameConditionManager.RegisterCondition(GameConditionMaker.MakeCondition(fallout, duration));
				}
			}
			else
			{
				GenExplosion.DoExplosion(pawn.Position, map, BlastRadius, DamageDefOf.Bomb, pawn);
			}
			if (!pawn.Dead) pawn.Kill(new DamageInfo(DamageDefOf.Bomb, 500f, 0f, -1f, pawn));
		}
	}
}
