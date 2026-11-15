using System.Collections.Generic;
using RimToll.AI;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;
using Verse.Sound;

namespace RimToll.Buildings
{
	public class Building_TollLogBarrier : Building
	{
		public const float LinkRange = 12f;

		private const int LiftTicks = 35;
		protected const int HoldTicks = 120;
		private const int MaxOpenTicks = 1500;
		private const int RequestTicks = 7500;
		private const int CheckInterval = 30;
		private const int PasserNear = 14;
		private const int MaxBreakers = 3;
		private const float ColonistRange = 9999f;
		private const float PasserRange = 16f;
		private const float PostAlong = 1f;
		private const float PivotRise = 0.175f;
		private const float LogLength = 5f;
		private const float LogWidth = 0.5f;
		private const float PostsLong = 3.5f;
		private const float PostsShort = 1.5f;
		private const float PostsRise = 0.25f;
		private const float LogHalf = 1.335f;
		private const float AsideGap = 0.6f;
		private const float LogLift = 0.05f;
		private const float CarriedLift = 0.04f;
		private const float HoldLow = 0.15f;
		private const float HoldSide = 0.3f;

		private static readonly string[] RotSuffix = { "_north", "_east", "_south", "_west" };

		protected float open;
		protected int holdUntil = -1;
		private bool keepAside;
		private Pawn handler;
		protected Pawn carrier;
		protected List<Pawn> passers = new List<Pawn>();
		private List<Pawn> forcers = new List<Pawn>();
		protected int requestUntil = -1;
		protected int openSince = -1;
		protected int arrivalSide;
		protected int asideX = -1;
		protected int asideZ = -1;
		protected bool towardAside;
		private float grip;

		private Material[] postMats;
		private Material logMat;
		private Material logEndMat;

		public bool LogAside => open >= 1f;

		public bool Blocking => open <= 0f;

		public bool WantsOpen
		{
			get
			{
				if (keepAside) return true;
				int now = Find.TickManager.TicksGame;
				if (now < requestUntil) return true;
				if (open <= 0f) return false;
				if (openSince >= 0 && now - openSince > MaxOpenTicks) return false;
				return now < holdUntil || PasserWaiting();
			}
		}

		public bool Holding => open >= 1f && !keepAside && WantsOpen;

		public bool Settled => open == (WantsOpen ? 1f : 0f);

		public bool TowardAside => towardAside;

		protected virtual string Noun => "Log";

		protected virtual JobDef MoveJob => RimTollDefOf.RimToll_MoveLog;

		protected virtual ThingDef BlockerDef => RimTollDefOf.RimToll_LogBlocker;

		protected virtual bool TravelersMayHandle => true;

		protected virtual int GripTicks => LiftTicks;

		protected virtual int FirstEnd(Pawn p) => -1;

		protected float Grip => grip;

		public bool Lets(Pawn p)
		{
			if (!Blocking || p == handler || p == carrier) return true;
			if (forcers.Count > 0 && forcers.Contains(p)) return false;
			if (p.Faction == Faction.OfPlayer) return true;
			Lord lord = p.GetLord();
			if (lord?.LordJob is LordJob_TollVisit visit)
			{
				TollCase c = GameComponent_TollState.Instance?.GetCase(visit.caseId);
				if (c == null) return !(lord.CurLordToil is LordToil_ExitMapDefending);
				return p == c.payer || (c.state == TollCase.Done && c.gate != this);
			}
			return true;
		}

		private bool AnyOnSide(List<Pawn> group, int side)
		{
			if (group == null) return false;
			for (int i = 0; i < group.Count; i++)
			{
				Pawn p = group[i];
				if (p == null || !p.Spawned || p.Map != Map || p.Downed) continue;
				if (Across(p.Position) * side >= 0) return true;
			}
			return false;
		}

		public bool RequestPassage(List<Pawn> group, Pawn first, IntVec3 from)
		{
			int origin = from.IsValid ? Across(from) : 0;
			int side = origin < 0 ? -1 : (origin > 0 ? 1 : 0);
			if (side != 0 && !AnyOnSide(group, side)) return false;
			int now = Find.TickManager.TicksGame;
			passers.Clear();
			if (first != null) passers.Add(first);
			if (group != null)
			{
				for (int i = 0; i < group.Count; i++)
				{
					if (group[i] != null && group[i] != first) passers.Add(group[i]);
				}
			}
			int votes = 0;
			for (int i = passers.Count > 1 ? 1 : 0; i < passers.Count; i++)
			{
				votes += Across(passers[i].Position) < 0 ? -1 : 1;
			}
			arrivalSide = side != 0 ? side : (passers.Count == 0 ? 0 : (votes < 0 ? -1 : 1));
			if (LogAside)
			{
				openSince = now;
				holdUntil = Mathf.Max(holdUntil, now + HoldTicks);
				return true;
			}
			requestUntil = now + RequestTicks;
			return true;
		}

		public virtual void Notify_Forced(List<Pawn> group)
		{
			forcers.Clear();
			for (int i = 0; i < group.Count; i++)
			{
				if (group[i] != null) forcers.Add(group[i]);
			}
			Map.reachability.ClearCache();
			SendBreakers();
		}

		public void GiveWay()
		{
			if (!Destroyed) Destroy(DestroyMode.KillFinalize);
		}

		private void TickForcers()
		{
			if (forcers.Count == 0) return;
			forcers.RemoveAll(p => p == null || !p.Spawned || p.Dead || p.Map != Map);
			if (forcers.Count == 0 || !Blocking)
			{
				forcers.Clear();
				Map.reachability.ClearCache();
				return;
			}
			SendBreakers();
		}

		private void SendBreakers()
		{
			int busy = 0;
			for (int i = 0; i < forcers.Count; i++)
			{
				if (Breaking(forcers[i])) busy++;
			}
			for (int i = 0; i < forcers.Count && busy < MaxBreakers; i++)
			{
				Pawn p = forcers[i];
				if (Breaking(p) || !CanBreak(p)) continue;
				Job job = JobMaker.MakeJob(JobDefOf.AttackMelee, this);
				job.maxNumMeleeAttacks = 40;
				job.expiryInterval = 1500;
				p.jobs.StartJob(job, JobCondition.InterruptForced);
				busy++;
			}
		}

		private bool Breaking(Pawn p)
		{
			Job cur = p?.CurJob;
			return cur != null && cur.def == JobDefOf.AttackMelee && cur.targetA.Thing == this;
		}

		private bool CanBreak(Pawn p)
		{
			if (p == null || !p.Spawned || p.Dead || p.Downed || p.InMentalState || p.jobs == null) return false;
			if (!p.RaceProps.Humanlike || p.WorkTagIsDisabled(WorkTags.Violent)) return false;
			return p.CanReach(this, PathEndMode.Touch, Danger.Deadly);
		}

		public virtual IntVec3 StandCell(bool aside)
		{
			return aside ? Position + new IntVec3(asideX, 0, 2 * asideZ).RotatedBy(Rotation) : Position;
		}

		public bool CarriedByOther(Pawn p)
		{
			return carrier != null && carrier != p;
		}

		public bool PlanCarry(Pawn p)
		{
			if (!LogAside)
			{
				int near = Across(p.Position) < 0 ? -1 : 1;
				int side = Rotation == Rot4.South || Rotation == Rot4.West ? -near : near;
				int end = FirstEnd(p);
				if (!TryAside(p, end, side) && !TryAside(p, -end, side) && !TryAside(p, end, -side) && !TryAside(p, -end, -side))
				{
					return false;
				}
			}
			return p.CanReach(StandCell(true), PathEndMode.OnCell, Danger.Some)
				&& p.CanReach(Position, PathEndMode.OnCell, Danger.Some);
		}

		protected virtual bool TryAside(Pawn p, int x, int z)
		{
			for (int step = 1; step <= 3; step++)
			{
				IntVec3 c = Position + new IntVec3(x, 0, step * z).RotatedBy(Rotation);
				if (!c.InBounds(Map) || !c.Walkable(Map)) return false;
			}
			IntVec3 stand = Position + new IntVec3(x, 0, 2 * z).RotatedBy(Rotation);
			if (!p.CanReach(stand, PathEndMode.OnCell, Danger.Some)) return false;
			asideX = x;
			asideZ = z;
			return true;
		}

		public virtual void BeginLift(Pawn p)
		{
			carrier = p;
			towardAside = !LogAside;
			grip = 0f;
			open = 0.5f;
			SyncBlockers();
			PlayMoveSound(towardAside);
		}

		public bool LiftTick()
		{
			grip = Mathf.MoveTowards(grip, 1f, 1f / GripTicks);
			return grip >= 1f;
		}

		public bool LowerTick()
		{
			grip = Mathf.MoveTowards(grip, 0f, 1f / GripTicks);
			if (grip > 0f) return false;
			SetDown(towardAside);
			return true;
		}

		protected virtual void SetDown(bool aside)
		{
			int now = Find.TickManager.TicksGame;
			carrier = null;
			grip = 0f;
			if (aside)
			{
				open = 1f;
				openSince = now;
				holdUntil = now + HoldTicks;
				requestUntil = -1;
			}
			else
			{
				open = 0f;
				openSince = -1;
				passers.Clear();
			}
			if (Spawned)
			{
				SyncBlockers();
				PlayMoveSound(aside);
			}
		}

		public void SnapToWanted()
		{
			SetDown(WantsOpen);
		}

		public void Notify_HandlerLeft(Pawn p)
		{
			if (handler == p) handler = null;
			if (carrier != p) return;
			SetDown(p.Spawned && Spawned && p.Map == Map ? CarryProgress(p) >= 0.5f : !towardAside);
		}

		protected void PlayMoveSound(bool raising)
		{
			SoundDef sound = raising ? def.building.soundDoorOpenManual : def.building.soundDoorCloseManual;
			sound?.PlayOneShot(new TargetInfo(Position, Map));
		}

		protected void SyncBlockers()
		{
			Map map = Map;
			bool want = Blocking;
			foreach (IntVec3 c in this.OccupiedRect())
			{
				Building_LogBlocker found = null;
				List<Thing> things = c.GetThingList(map);
				for (int i = 0; i < things.Count; i++)
				{
					if (things[i] is Building_LogBlocker blocker)
					{
						found = blocker;
						break;
					}
				}
				if (want && found == null)
				{
					if (c.GetEdifice(map) != null) continue;
					Thing made = ThingMaker.MakeThing(BlockerDef);
					made.SetFaction(Faction);
					GenSpawn.Spawn(made, c, map);
				}
				else if (!want && found != null)
				{
					found.Destroy();
				}
			}
		}

		private void RemoveBlockers()
		{
			Map map = Map;
			foreach (IntVec3 c in this.OccupiedRect())
			{
				Building_LogBlocker blocker = c.GetFirstThing<Building_LogBlocker>(map);
				if (blocker != null && !blocker.Destroyed) blocker.Destroy();
			}
		}

		public override void SpawnSetup(Map map, bool respawningAfterLoad)
		{
			base.SpawnSetup(map, respawningAfterLoad);
			if (!respawningAfterLoad) SyncBlockers();
			TollUtility.Notify_LayoutChanged(map);
		}

		public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
		{
			Map map = Map;
			RemoveBlockers();
			base.DeSpawn(mode);
			TollUtility.Notify_LayoutChanged(map);
		}

		protected override void Tick()
		{
			base.Tick();
			if (!Spawned || !this.IsHashIntervalTick(CheckInterval)) return;
			SyncBlockers();
			if (passers.Count > 0) passers.RemoveAll(p => p == null || !p.Spawned);
			TickForcers();
			if (carrier != null && (!carrier.Spawned || carrier.Dead || carrier.Map != Map)) Notify_HandlerLeft(carrier);
			if (HandlerBusy()) return;
			handler = null;
			if (carrier != null) Notify_HandlerLeft(carrier);
			if (Settled) return;
			Pawn best = Nearest(Map.mapPawns.FreeColonistsSpawned, ColonistRange);
			if (best == null && TravelersMayHandle) best = Nearest(passers, PasserRange);
			if (best != null) Assign(best, ordered: false);
		}

		private bool HandlerBusy()
		{
			if (handler == null || !handler.Spawned || handler.Dead) return false;
			Job cur = handler.CurJob;
			return cur != null && cur.def == MoveJob && cur.targetA.Thing == this;
		}

		protected int Across(IntVec3 c)
		{
			return Rotation.IsHorizontal ? c.x - Position.x : c.z - Position.z;
		}

		private static int DistanceTo(CellRect rect, IntVec3 c)
		{
			int dx = c.x < rect.minX ? rect.minX - c.x : (c.x > rect.maxX ? c.x - rect.maxX : 0);
			int dz = c.z < rect.minZ ? rect.minZ - c.z : (c.z > rect.maxZ ? c.z - rect.maxZ : 0);
			return dx + dz;
		}

		private bool PasserWaiting()
		{
			if (arrivalSide == 0) return false;
			CellRect own = this.OccupiedRect();
			for (int i = 0; i < passers.Count; i++)
			{
				Pawn p = passers[i];
				if (p == null || p == handler || !p.Spawned || p.Map != Map || p.Downed) continue;
				if (Across(p.Position) * arrivalSide < 0) continue;
				if (DistanceTo(own, p.Position) <= PasserNear) return true;
			}
			return false;
		}

		private Pawn Nearest(List<Pawn> pool, float range)
		{
			Pawn best = null;
			float bestDist = range * range;
			for (int i = 0; i < pool.Count; i++)
			{
				Pawn p = pool[i];
				if (p == null || !p.Spawned || p.Map != Map) continue;
				float d = p.Position.DistanceToSquared(Position);
				if (d > bestDist || !CanHandle(p)) continue;
				bestDist = d;
				best = p;
			}
			return best;
		}

		private bool CanHandle(Pawn p)
		{
			if (p.Dead || p.Downed || p.InMentalState || p.Drafted || p.IsPrisoner || !p.Awake()) return false;
			if (!p.RaceProps.Humanlike || p.jobs == null) return false;
			if (p.DevelopmentalStage != DevelopmentalStage.Adult && p.DevelopmentalStage != DevelopmentalStage.Child) return false;
			if (p.health?.capacities == null || !p.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation)) return false;
			Job cur = p.CurJob;
			if (cur != null && (cur.playerForced || !cur.def.playerInterruptible || !cur.def.casualInterruptible)) return false;
			if (cur != null && cur.bill is Bill_Medical) return false;
			if (p.carryTracker?.CarriedThing is Pawn) return false;
			if (p.Faction == Faction.OfPlayer && p.GetLord() != null) return false;
			return p.CanReach(this, PathEndMode.Touch, Danger.Some);
		}

		private void Assign(Pawn p, bool ordered)
		{
			Job job = JobMaker.MakeJob(MoveJob, this);
			handler = p;
			Map.reachability.ClearCache();
			if (ordered)
			{
				job.playerForced = true;
				p.jobs.TryTakeOrderedJob(job, JobTag.Misc);
				return;
			}
			p.jobs.StartJob(job, JobCondition.InterruptForced, null, resumeCurJobAfterwards: p.Faction == Faction.OfPlayer);
		}

		protected static Vector3 Turned(Vector3 v, Rot4 rot)
		{
			switch (rot.AsInt)
			{
				case 1: return new Vector3(v.z, v.y, -v.x);
				case 2: return new Vector3(-v.x, v.y, -v.z);
				case 3: return new Vector3(-v.z, v.y, v.x);
				default: return v;
			}
		}

		protected virtual float CarryProgress(Pawn p)
		{
			Vector3 from = Position.ToVector3Shifted();
			Vector3 span = StandCell(true).ToVector3Shifted() - from;
			Vector3 done = p.DrawPos - from;
			float length = span.x * span.x + span.z * span.z;
			if (length <= 0f) return 0f;
			return Mathf.Clamp01((done.x * span.x + done.z * span.z) / length);
		}

		protected override void DrawAt(Vector3 drawLoc, bool flip = false)
		{
			DrawPosts(drawLoc);
			DrawLog(drawLoc);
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
			Vector3 size = rot.IsHorizontal
				? new Vector3(PostsShort, 1f, PostsLong)
				: new Vector3(PostsLong, 1f, PostsShort);
			Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(posts, Quaternion.identity, size), postMats[rot.AsInt], 0);
		}

		private void DrawLog(Vector3 drawLoc)
		{
			if (logMat == null)
			{
				logMat = MaterialPool.MatFrom(def.graphicData.texPath + "_Log", ShaderDatabase.Cutout);
				logEndMat = MaterialPool.MatFrom(def.graphicData.texPath + "_LogEnd", ShaderDatabase.Cutout);
			}
			Rot4 rot = Rotation;
			Vector3 onStumps = drawLoc;
			onStumps.y += LogLift;
			onStumps.z += PivotRise;
			Vector3 onGround = drawLoc + Turned(new Vector3(asideX * PostAlong, 0f, asideZ * (AsideGap + LogHalf)), rot);
			onGround.y += LogLift;

			Vector3 pos;
			float angle;
			bool upright = false;
			if (carrier != null && carrier.Spawned)
			{
				float progress = CarryProgress(carrier);
				angle = rot.AsAngle + 90f * Mathf.SmoothStep(0f, 1f, progress);
				float rad = angle * Mathf.Deg2Rad;
				Vector3 held = carrier.DrawPos;
				held.x -= HoldSide * Mathf.Sin(rad);
				held.z -= HoldLow * Mathf.Abs(Mathf.Cos(rad));
				held.y += CarriedLift;
				float taken = Mathf.SmoothStep(0f, 1f, grip);
				pos = Vector3.Lerp(progress < 0.5f ? onStumps : onGround, held, taken);
				if (taken > 0f) pos.y = held.y;
			}
			else
			{
				bool aside = LogAside;
				pos = aside ? onGround : onStumps;
				upright = rot.IsHorizontal != aside;
				angle = upright ? 90f : rot.AsAngle + (aside ? 90f : 0f);
			}
			Matrix4x4 matrix = Matrix4x4.TRS(pos, Quaternion.AngleAxis(angle, Vector3.up), new Vector3(LogLength, 1f, LogWidth));
			Graphics.DrawMesh(MeshPool.plane10, matrix, upright ? logEndMat : logMat, 0);
		}

		public override string GetInspectString()
		{
			string s = base.GetInspectString();
			if (!s.NullOrEmpty()) s += "\n";
			s += TollUtility.BoothInRange(this)
				? "RimToll.BarrierLinked".Translate()
				: "RimToll.BarrierUnlinked".Translate((int)LinkRange);
			if (!Settled && !HandlerBusy()) s += "\n" + ("RimToll." + Noun + "Waiting").Translate();
			return s;
		}

		public override IEnumerable<Gizmo> GetGizmos()
		{
			foreach (Gizmo g in base.GetGizmos()) yield return g;

			yield return new Command_Action
			{
				defaultLabel = "RimToll.Guide.GizmoLabel".Translate(),
				defaultDesc = "RimToll.Guide.GizmoDesc".Translate(),
				icon = TexButton.Info,
				action = () => UI.Window_TollGuide.Open(1),
			};

			yield return new Command_Toggle
			{
				defaultLabel = ("RimToll.Gizmo" + Noun + "Aside").Translate(),
				defaultDesc = ("RimToll.Gizmo" + Noun + "AsideDesc").Translate(),
				icon = TexCommand.HoldOpen,
				isActive = () => keepAside,
				toggleAction = delegate { keepAside = !keepAside; },
			};
		}

		public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
		{
			foreach (FloatMenuOption o in base.GetFloatMenuOptions(selPawn)) yield return o;
			if (Settled || HandlerBusy()) yield break;
			string label = ("RimToll." + Noun + (WantsOpen ? "Aside" : "Back")).Translate();
			if (!selPawn.CanReach(this, PathEndMode.Touch, Danger.Deadly))
			{
				yield return new FloatMenuOption(label + " (" + "NoPath".Translate() + ")", null);
				yield break;
			}
			yield return FloatMenuUtility.DecoratePrioritizedTask(
				new FloatMenuOption(label, () => Assign(selPawn, ordered: true)), selPawn, this);
		}

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Values.Look(ref open, "open");
			Scribe_Values.Look(ref holdUntil, "holdUntil", -1);
			Scribe_Values.Look(ref keepAside, "keepRaised");
			Scribe_References.Look(ref handler, "handler");
			Scribe_References.Look(ref carrier, "carrier");
			Scribe_Collections.Look(ref passers, "passers", LookMode.Reference);
			Scribe_Collections.Look(ref forcers, "forcers", LookMode.Reference);
			Scribe_Values.Look(ref requestUntil, "requestUntil", -1);
			Scribe_Values.Look(ref openSince, "openSince", -1);
			Scribe_Values.Look(ref arrivalSide, "arrivalSide");
			Scribe_Values.Look(ref asideX, "asideX", -1);
			Scribe_Values.Look(ref asideZ, "asideZ", -1);
			Scribe_Values.Look(ref towardAside, "towardAside");
			Scribe_Values.Look(ref grip, "grip");
			if (Scribe.mode == LoadSaveMode.PostLoadInit)
			{
				if (passers == null) passers = new List<Pawn>();
				if (forcers == null) forcers = new List<Pawn>();
				passers.RemoveAll(p => p == null);
				forcers.RemoveAll(p => p == null);
				if (asideX == 0) asideX = -1;
				if (asideZ == 0) asideZ = -1;
				if (carrier == null && open > 0f && open < 1f) open = towardAside ? 1f : 0f;
			}
		}
	}
}
