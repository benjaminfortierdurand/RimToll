using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimToll.Buildings
{
	public class Building_TollConeBarrier : Building_TollLogBarrier
	{
		private const int ConeCount = 4;
		private const int PickTicks = 8;
		private const float ConeSize = 0.9f;
		private const float Spread = 0.8f;
		private const float Stagger = 0.18f;
		private const float Reach = 0.35f;
		private const float Behind = 0.2f;
		private const float OnLine = 0.5f;
		private const float StackOut = 0.35f;
		private const float StackAhead = 0.3f;
		private const float StackStep = 0.1f;
		private const float StackLayer = 0.002f;
		private const float HeldSide = 0.3f;
		private const float HeldLow = 0.1f;
		private const float HeldLift = 0.04f;
		private const float GroundLift = 0.05f;

		private static readonly float[] FallAngle = { -105f, 165f, 80f, -160f };
		private static readonly float[] FallPush = { 0.5f, 0.95f, 0.4f, 0.8f };
		private static readonly float[] FallSlide = { 0.25f, 0.05f, -0.05f, -0.25f };

		private bool toppled;
		private int pushSide = 1;
		private int handled;
		private Material coneMat;

		public bool Toppled => toppled;

		public IntVec3 StartCell => !LogAside ? EndCell(false) : (toppled ? EndCell(true) : StandCell(true));

		protected override string Noun => "Cones";

		protected override JobDef MoveJob => RimTollDefOf.RimToll_MoveCones;

		protected override ThingDef BlockerDef => RimTollDefOf.RimToll_ConeBlocker;

		protected override bool TravelersMayHandle => !toppled;

		protected override int GripTicks => PickTicks;

		protected override int FirstEnd(Pawn p)
		{
			return AlongOf(p.Position.ToVector3Shifted()) < 0f ? 1 : -1;
		}

		public IntVec3 EndCell(bool near)
		{
			return Position + new IntVec3(near ? asideX : -asideX, 0, 0).RotatedBy(Rotation);
		}

		public override IntVec3 StandCell(bool aside)
		{
			return aside ? Position + new IntVec3(asideX, 0, asideZ).RotatedBy(Rotation) : Position;
		}

		protected override bool TryAside(Pawn p, int x, int z)
		{
			IntVec3 c = Position + new IntVec3(x, 0, z).RotatedBy(Rotation);
			if (!c.InBounds(Map) || !c.Walkable(Map)) return false;
			if (!p.CanReach(c, PathEndMode.OnCell, Danger.Some)) return false;
			asideX = x;
			asideZ = z;
			return true;
		}

		public override void BeginLift(Pawn p)
		{
			handled = 0;
			base.BeginLift(p);
		}

		public override void Notify_Forced(List<Pawn> group)
		{
			if (!Blocking) return;
			int votes = 0;
			passers.Clear();
			for (int i = 0; i < group.Count; i++)
			{
				Pawn p = group[i];
				if (p == null) continue;
				passers.Add(p);
				if (p.Spawned && p.Map == Map) votes += Across(p.Position) < 0 ? -1 : 1;
			}
			arrivalSide = votes < 0 ? -1 : 1;
			pushSide = Rotation == Rot4.South || Rotation == Rot4.West ? arrivalSide : -arrivalSide;
			int now = Find.TickManager.TicksGame;
			toppled = true;
			open = 1f;
			openSince = now;
			holdUntil = now + HoldTicks;
			requestUntil = -1;
			SyncBlockers();
			Map.reachability.ClearCache();
			PlayMoveSound(false);
		}

		protected override void SetDown(bool aside)
		{
			if (!aside) toppled = false;
			handled = 0;
			base.SetDown(aside);
		}

		protected override float CarryProgress(Pawn p)
		{
			if (Mathf.Abs(AcrossOf(p.DrawPos)) >= OnLine) return 1f;
			return Mathf.Clamp01((AlongOf(p.DrawPos) * asideX + 1f) / 2f);
		}

		protected override void Tick()
		{
			base.Tick();
			if (Spawned && carrier != null && carrier.Spawned && carrier.Map == Map) Sweep();
		}

		private float SpotOf(int order)
		{
			float fromFar = (order - (ConeCount - 1) / 2f) * Spread;
			return towardAside ? fromFar : -fromFar;
		}

		private void Sweep()
		{
			if (Grip < 1f) return;
			Vector3 pos = carrier.DrawPos;
			float at = AlongOf(pos) * asideX;
			bool onLine = Mathf.Abs(AcrossOf(pos)) < OnLine;
			while (handled < ConeCount)
			{
				float spot = SpotOf(handled);
				bool got = towardAside
					? at >= spot - Reach && (handled > 0 || onLine)
					: onLine && at <= spot - Behind;
				if (!got) break;
				handled++;
			}
		}

		private Vector3 Local(float along, float across)
		{
			return Turned(new Vector3(along, 0f, across), Rotation);
		}

		private float AlongOf(Vector3 world)
		{
			Vector3 d = world - Position.ToVector3Shifted();
			Vector3 axis = Turned(Vector3.right, Rotation);
			return d.x * axis.x + d.z * axis.z;
		}

		private float AcrossOf(Vector3 world)
		{
			Vector3 d = world - Position.ToVector3Shifted();
			Vector3 axis = Turned(Vector3.forward, Rotation);
			return d.x * axis.x + d.z * axis.z;
		}

		protected override void DrawAt(Vector3 drawLoc, bool flip = false)
		{
			if (coneMat == null) coneMat = MaterialPool.MatFrom(def.graphicData.texPath + "_Cone", ShaderDatabase.Cutout);
			bool carried = carrier != null && carrier.Spawned;
			Vector3 ground = drawLoc;
			ground.y += GroundLift;
			int stacked = 0;
			Vector3 nextSpot = ground;
			for (int i = 0; i < ConeCount; i++)
			{
				float along = (i - (ConeCount - 1) / 2f) * Spread;
				float across = i % 2 == 0 ? Stagger : -Stagger;
				int fromFar = asideX > 0 ? i : ConeCount - 1 - i;
				bool standing;
				if (!carried) standing = Blocking;
				else if (towardAside) standing = fromFar >= handled;
				else standing = ConeCount - 1 - fromFar < handled;
				Vector3 spot = ground + Local(along, across);
				if (carried && !towardAside && ConeCount - 1 - fromFar == handled) nextSpot = spot;
				if (standing)
				{
					DrawCone(spot, 0f);
				}
				else if (toppled)
				{
					DrawCone(ground + Local(along + FallSlide[i], across + pushSide * FallPush[i]), FallAngle[i]);
				}
				else
				{
					stacked++;
				}
			}
			if (stacked == 0) return;
			Vector3 foot = ground + Local(asideX * (1f + StackOut), asideZ * (1f + StackAhead));
			if (carried)
			{
				Vector3 held = carrier.DrawPos;
				held.x += HeldSide;
				held.z -= HeldLow;
				held.y += HeldLift;
				Vector3 from = towardAside || handled == 0 ? foot : nextSpot;
				foot = Vector3.Lerp(from, held, Mathf.SmoothStep(0f, 1f, Grip));
				if (Grip > 0f) foot.y = held.y;
			}
			for (int k = 0; k < stacked; k++)
			{
				DrawCone(foot + new Vector3(0f, k * StackLayer, k * StackStep), 0f);
			}
		}

		private void DrawCone(Vector3 pos, float angle)
		{
			Matrix4x4 matrix = Matrix4x4.TRS(pos, Quaternion.AngleAxis(angle, Vector3.up), new Vector3(ConeSize, 1f, ConeSize));
			Graphics.DrawMesh(MeshPool.plane10, matrix, coneMat, 0);
		}

		public override string GetInspectString()
		{
			string s = base.GetInspectString();
			if (toppled) s += "\n" + "RimToll.ConesDown".Translate();
			return s;
		}

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Values.Look(ref toppled, "toppled");
			Scribe_Values.Look(ref pushSide, "pushSide", 1);
			Scribe_Values.Look(ref handled, "handled");
		}
	}
}
