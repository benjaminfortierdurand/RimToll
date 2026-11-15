using System.Collections.Generic;
using RimToll.Buildings;
using Verse;
using Verse.AI;

namespace RimToll.Jobs
{
	public class JobDriver_MoveLog : JobDriver
	{
		private Building_TollLogBarrier Barrier => job.GetTarget(TargetIndex.A).Thing as Building_TollLogBarrier;

		public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

		protected override IEnumerable<Toil> MakeNewToils()
		{
			this.FailOnDespawnedOrNull(TargetIndex.A);
			this.FailOn(() => Barrier == null);
			AddFinishAction(delegate { Barrier?.Notify_HandlerLeft(pawn); });

			Toil plan = Toils_General.Do(delegate
			{
				Building_TollLogBarrier barrier = Barrier;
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
					return;
				}
				job.SetTarget(TargetIndex.B, barrier.StandCell(barrier.LogAside));
				job.SetTarget(TargetIndex.C, barrier.StandCell(!barrier.LogAside));
			});
			yield return plan;
			yield return Toils_Goto.GotoCell(TargetIndex.B, PathEndMode.OnCell);

			var lift = new Toil { defaultCompleteMode = ToilCompleteMode.Never };
			lift.initAction = delegate
			{
				Barrier.BeginLift(pawn);
				job.locomotionUrgency = LocomotionUrgency.Walk;
			};
			lift.tickAction = delegate
			{
				if (Barrier.LiftTick()) ReadyForNextToil();
			};
			yield return lift;
			yield return Toils_Goto.GotoCell(TargetIndex.C, PathEndMode.OnCell);

			var lower = new Toil { defaultCompleteMode = ToilCompleteMode.Never };
			lower.tickAction = delegate
			{
				if (Barrier.LowerTick()) ReadyForNextToil();
			};
			yield return lower;

			var hold = new Toil { defaultCompleteMode = ToilCompleteMode.Never };
			hold.tickAction = delegate
			{
				if (!Barrier.Holding) ReadyForNextToil();
			};
			yield return hold;
			yield return Toils_Jump.JumpIf(plan, () => !Barrier.Settled);
		}
	}
}
