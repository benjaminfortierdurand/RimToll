using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimToll.Buildings
{
	public class Building_LogBlocker : Building_Door
	{
		private const int OwnerCheckInterval = 250;

		private Building_TollLogBarrier owner;

		public Building_TollLogBarrier Owner
		{
			get
			{
				if (!Spawned) return null;
				if (owner == null || !owner.Spawned) owner = Position.GetFirstThing<Building_TollLogBarrier>(Map);
				return owner;
			}
		}

		protected override bool CanDrawMovers => false;

		public override bool PawnCanOpen(Pawn p)
		{
			if (!base.PawnCanOpen(p)) return false;
			Building_TollLogBarrier barrier = Owner;
			return barrier == null || barrier.Lets(p);
		}

		public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
		{
			if (Destroyed) return;
			base.Destroy(mode);
		}

		public override void PreApplyDamage(ref DamageInfo dinfo, out bool absorbed)
		{
			absorbed = true;
			if (dinfo.Def != null && dinfo.Def.isExplosive) return;
			Building_TollLogBarrier barrier = Owner;
			if (barrier != null && !barrier.Destroyed) barrier.TakeDamage(dinfo);
		}

		protected override void Tick()
		{
			base.Tick();
			if (Spawned && this.IsHashIntervalTick(OwnerCheckInterval) && Owner == null) Destroy();
		}

		protected override void DrawAt(Vector3 drawLoc, bool flip = false)
		{
		}

		public override IEnumerable<Gizmo> GetGizmos()
		{
			yield break;
		}
	}
}
