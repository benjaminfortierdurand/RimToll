using System.Collections.Generic;
using RimToll.AI;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI.Group;
using Verse.Sound;

namespace RimToll.Buildings
{
	public class Building_TollBarrier : Building
	{
		public const float LinkRange = 12f;

		protected const float PostAlong = 1f;
		protected const float PivotRise = 0.175f;
		protected const float ArmLength = 5f;
		protected const float ArmWidth = 0.5f;

		private const int MoveTicks = 40;
		private const int ScanInterval = 10;
		private const int ScanMargin = 2;
		private const float MaxAngle = 82f;
		private const float PostsLong = 3.5f;
		private const float PostsShort = 1.5f;
		private const float PostsRise = 0.25f;
		private const float StandingLength = 0.42f;

		private static readonly string[] RotSuffix = { "_north", "_east", "_south", "_west" };

		protected float open;
		protected int holdUntil = -1;
		protected bool keepRaised;

		private bool crossing;
		private Material[] postMats;
		private Material[] armMats;

		public bool IsOpen => open >= 1f;

		protected virtual string KeepOpenKey => "RimToll.GizmoKeepRaised";

		public virtual void RaiseFor(int ticks)
		{
			holdUntil = Mathf.Max(holdUntil, Find.TickManager.TicksGame + ticks);
		}

		protected override void Tick()
		{
			base.Tick();
			if (Spawned) TickBarrier();
		}

		protected virtual void TickBarrier()
		{
			if (this.IsHashIntervalTick(ScanInterval)) crossing = AnyoneCrossing();
			bool want = keepRaised || crossing || Find.TickManager.TicksGame < holdUntil;
			float target = want ? 1f : 0f;
			if (open == target) return;
			if (open <= 0f || open >= 1f) PlayMoveSound(want);
			open = Mathf.MoveTowards(open, target, 1f / MoveTicks);
		}

		protected void PlayMoveSound(bool raising)
		{
			SoundDef sound = raising ? def.building.soundDoorOpenManual : def.building.soundDoorCloseManual;
			sound?.PlayOneShot(new TargetInfo(Position, Map));
		}

		private bool AnyoneCrossing()
		{
			Map map = Map;
			CellRect own = this.OccupiedRect();
			CellRect scan = own.ExpandedBy(ScanMargin);
			foreach (IntVec3 c in scan)
			{
				if (!c.InBounds(map)) continue;
				List<Thing> things = map.thingGrid.ThingsListAtFast(c);
				for (int i = 0; i < things.Count; i++)
				{
					if (!(things[i] is Pawn p) || !LiftsFor(p)) continue;
					if (own.Contains(c)) return true;
					if (p.pather == null || !p.pather.Moving) continue;
					if (DistanceTo(own, p.pather.nextCell) < DistanceTo(own, c)) return true;
				}
			}
			return false;
		}

		protected static int DistanceTo(CellRect rect, IntVec3 c)
		{
			int dx = c.x < rect.minX ? rect.minX - c.x : (c.x > rect.maxX ? c.x - rect.maxX : 0);
			int dz = c.z < rect.minZ ? rect.minZ - c.z : (c.z > rect.maxZ ? c.z - rect.maxZ : 0);
			return dx + dz;
		}

		private static bool LiftsFor(Pawn p)
		{
			if (p.Dead || p.Downed) return false;
			Faction faction = p.Faction;
			if (faction == null) return false;
			if (faction == Faction.OfPlayer) return true;
			if (faction.HostileTo(Faction.OfPlayer)) return false;
			Lord lord = p.GetLord();
			if (lord?.LordJob is LordJob_TollVisit visit)
			{
				TollCase c = GameComponent_TollState.Instance?.GetCase(visit.caseId);
				return c != null && (c.state == TollCase.Done || p == c.payer);
			}
			return true;
		}

		protected override void DrawAt(Vector3 drawLoc, bool flip = false)
		{
			DrawPosts(drawLoc);
			DrawArm(drawLoc);
		}

		private void DrawPosts(Vector3 drawLoc)
		{
			if (postMats == null)
			{
				postMats = new Material[4];
				for (int i = 0; i < 4; i++)
				{
					postMats[i] = MaterialPool.MatFrom(def.graphicData.texPath + "_Posts" + RotSuffix[i], ShaderDatabase.Cutout);
				}
			}
			Rot4 rot = Rotation;
			Vector3 posts = drawLoc;
			posts.z += PostsRise;
			Vector3 postsSize = rot.IsHorizontal
				? new Vector3(PostsShort, 1f, PostsLong)
				: new Vector3(PostsLong, 1f, PostsShort);
			Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(posts, Quaternion.identity, postsSize), postMats[rot.AsInt], 0);
		}

		protected virtual void DrawArm(Vector3 drawLoc)
		{
			if (armMats == null)
			{
				armMats = new Material[4];
				for (int i = 0; i < 4; i++)
				{
					string path = def.graphicData.texPath + "_Arm";
					if (new Rot4(i).IsHorizontal) path += RotSuffix[i];
					armMats[i] = MaterialPool.MatFrom(path, ShaderDatabase.Cutout);
				}
			}
			Rot4 rot = Rotation;
			float lift = Mathf.SmoothStep(0f, 1f, open);
			Vector3 pivot = drawLoc;
			pivot.y = AltitudeLayer.MoteOverhead.AltitudeFor();
			pivot.z += PivotRise;
			Mesh mesh = MeshPool.plane10;
			float angle;
			float length = ArmLength;

			if (rot == Rot4.North)
			{
				pivot.x -= PostAlong;
				angle = -MaxAngle * lift;
			}
			else if (rot == Rot4.South)
			{
				pivot.x += PostAlong;
				angle = MaxAngle * lift;
				mesh = MeshPool.plane10Flip;
			}
			else if (rot == Rot4.East)
			{
				pivot.z += PostAlong;
				float along = Mathf.Lerp(1f, -StandingLength, lift);
				angle = along >= 0f ? 90f : -90f;
				length *= Mathf.Max(0.02f, Mathf.Abs(along));
			}
			else
			{
				pivot.z -= PostAlong;
				angle = -90f;
				length *= Mathf.Lerp(1f, StandingLength, lift);
			}

			Matrix4x4 matrix = Matrix4x4.TRS(pivot, Quaternion.AngleAxis(angle, Vector3.up), new Vector3(length, 1f, ArmWidth));
			Graphics.DrawMesh(mesh, matrix, armMats[rot.AsInt], 0);
		}

		public override string GetInspectString()
		{
			string s = base.GetInspectString();
			if (!s.NullOrEmpty()) s += "\n";
			s += TollUtility.BoothInRange(this)
				? "RimToll.BarrierLinked".Translate()
				: "RimToll.BarrierUnlinked".Translate((int)LinkRange);
			return s;
		}

		public override IEnumerable<Gizmo> GetGizmos()
		{
			foreach (Gizmo g in base.GetGizmos()) yield return g;

			yield return new Command_Toggle
			{
				defaultLabel = KeepOpenKey.Translate(),
				defaultDesc = (KeepOpenKey + "Desc").Translate(),
				icon = TexCommand.HoldOpen,
				isActive = () => keepRaised,
				toggleAction = delegate { keepRaised = !keepRaised; },
			};
		}

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Values.Look(ref open, "open");
			Scribe_Values.Look(ref holdUntil, "holdUntil", -1);
			Scribe_Values.Look(ref keepRaised, "keepRaised");
		}
	}
}
