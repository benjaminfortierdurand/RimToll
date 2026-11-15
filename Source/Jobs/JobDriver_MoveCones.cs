using System;
using System.Collections.Generic;
using RimToll.Buildings;
using Verse;
using Verse.AI;

namespace RimToll.Jobs
{
	public class JobDriver_MoveCones : JobDriver
	{
		private Building_TollConeBarrier Barrier => job.GetTarget(TargetIndex.A).Thing as Building_TollConeBarrier;

		public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

		protected override IEnumerable<Toil> MakeNewToils()
		{
			this.FailOnDespawnedOrNull(TargetIndex.A);
			this.FailOn(() => Barrier == null);
			AddFinishAction(delegate { Barrier?.Notify_HandlerLeft(pawn); });

			Toil plan = Toils_General.Do(delegate
			{
				Building_TollConeBarrier barrier = Barrier;
				job.locomotionUrgency = LocomotionUrgency.Jog;
				if (barrier.CarriedByOther(pawn))
				{
					EndJobWith(JobCondition.Incompletable);
					return;
				}
				if (!barrier.PlanCarry(pawn))
				{
					barrier.SnapToWanted();
					EndJobWith(JobCondition.Incompletable);
				}
			});
			yield return plan;
			yield return WalkTo(() => Barrier.StartCell);

			var take = new Toil { defaultCompleteMode = ToilCompleteMode.Never };
			take.initAction = delegate
			{
				Barrier.BeginLift(pawn);
				job.locomotionUrgency = LocomotionUrgency.Walk;
			};
			take.tickAction = delegate
			{
				if (Barrier.LiftTick()) ReadyForNextToil();
			};
			yield return take;
			yield return WalkTo(() => Barrier.EndCell(true));
			yield return WalkTo(() => Barrier.TowardAside ? Barrier.StandCell(true) : Barrier.EndCell(false));

			var put = new Toil { defaultCompleteMode = ToilCompleteMode.Never };
			put.tickAction = delegate
			{
				if (Barrier.LowerTick()) ReadyForNextToil();
			};
			yield return put;

			var hold = new Toil { defaultCompleteMode = ToilCompleteMode.Never };
			hold.tickAction = delegate
			{
				if (!Barrier.Holding) ReadyForNextToil();
			};
			yield return hold;
			yield return Toils_Jump.JumpIf(plan, () => !Barrier.Settled);
		}

		private Toil WalkTo(Func<IntVec3> cell)
		{
			var toil = new Toil { defaultCompleteMode = ToilCompleteMode.PatherArrival };
			toil.initAction = delegate
			{
				pawn.pather.StartPath(cell(), PathEndMode.OnCell);
			};
			return toil;
		}
	}
}
