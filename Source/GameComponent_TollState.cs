using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimToll.AI;
using RimToll.Buildings;
using RimToll.Letters;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;
using Verse.Sound;

namespace RimToll
{
	public class GameComponent_TollState : GameComponent
	{
		private const int CheckInterval = 250;

		public static GameComponent_TollState Instance { get; private set; }

		public static bool SuppressPatch;

		private List<TollCase> cases = new List<TollCase>();
		private List<FactionTollMemory> memories = new List<FactionTollMemory>();
		private List<TollWorker> workers = new List<TollWorker>();
		private List<TollThreat> threats = new List<TollThreat>();
		private List<int> pendingSwaps = new List<int>();
		private readonly List<Lord> pendingOpens = new List<Lord>();
		private List<int> pendingRestores = new List<int>();
		private List<int> gateWaits = new List<int>();
		private List<TollExit> exits = new List<TollExit>();
		private int nextId = 1;
		private int totalCollected;
		private int lastRecruitOfferTick = -999999;
		private bool barrierNoticeDone;
		private TollWanted wanted;
		private TollLevy levy;
		private int levyBase;

		private const int RecruitOfferCooldown = 15 * 60000;
		private const int GateWaitTicks = 7500;
		private const int ForceWaitTicks = 3000;
		private const int GateCheckInterval = 15;
		private const int PassedStrikeTicks = 400;
		private const int UnstoppedStrikeTicks = 1500;
		private const string DeserterFactionDef = "VFEE_Deserters";
		private const string DeserterArmorDef = "VFEE_Apparel_ArmorDeserter";
		private const string DeserterHelmetDef = "VFEE_Apparel_DeserterHelmet";

		public int TotalCollected => totalCollected;

		public TollWanted Wanted => wanted;

		public TollLevy Levy => levy;

		public int CollectedSinceLevy => Mathf.Max(0, totalCollected - levyBase);

		public GameComponent_TollState(Game game)
		{
			Instance = this;
		}

		public override void FinalizeInit()
		{
			base.FinalizeInit();
			Instance = this;
		}

		public override void StartedNewGame()
		{
			base.StartedNewGame();
			barrierNoticeDone = true;
		}

		public override void LoadedGame()
		{
			base.LoadedGame();
			FreeRecruitedBeggars();
			if (barrierNoticeDone) return;
			barrierNoticeDone = true;
			var posts = new List<Thing>();
			List<Map> maps = Find.Maps;
			for (int i = 0; i < maps.Count; i++)
			{
				if (!maps[i].IsPlayerHome) continue;
				List<Thing> booths = maps[i].listerThings.ThingsOfDef(RimTollDefOf.RimToll_TollBooth);
				for (int j = 0; j < booths.Count; j++)
				{
					if (booths[j] is Buildings.Building_TollBooth booth && booth.Spawned && booth.SwitchedOn && !booth.HasBarrier) posts.Add(booth);
				}
			}
			if (posts.Count == 0) return;
			Find.LetterStack.ReceiveLetter("RimToll.LetterBarrierLabel".Translate(),
				"RimToll.LetterBarrierText".Translate((int)Buildings.Building_TollLogBarrier.LinkRange),
				LetterDefOf.NeutralEvent, new LookTargets(posts));
		}

		public TollCase GetCase(int id)
		{
			for (int i = 0; i < cases.Count; i++)
			{
				if (cases[i].id == id) return cases[i];
			}
			return null;
		}

		public List<FactionTollMemory> AllMemories => memories;

		public List<TollCase> CasesOn(Map map)
		{
			var list = new List<TollCase>();
			for (int i = 0; i < cases.Count; i++)
			{
				if (cases[i].map == map && cases[i].LordAlive) list.Add(cases[i]);
			}
			return list;
		}

		public FactionTollMemory MemoryFor(Faction faction, bool createIfMissing)
		{
			if (faction == null) return null;
			for (int i = 0; i < memories.Count; i++)
			{
				if (memories[i].faction == faction) return memories[i];
			}
			if (!createIfMissing) return null;
			var m = new FactionTollMemory { faction = faction };
			memories.Add(m);
			return m;
		}

		public float ResentmentFor(Faction faction)
		{
			return MemoryFor(faction, createIfMissing: false)?.Current(Find.TickManager.TicksGame) ?? 0f;
		}

		private bool RecruitAllowed()
		{
			if (workers.Count > 0) return false;
			return Find.TickManager.TicksGame - lastRecruitOfferTick >= RecruitOfferCooldown;
		}

		public int ContractEndFor(Pawn p)
		{
			for (int i = 0; i < workers.Count; i++)
			{
				if (workers[i].pawn == p) return workers[i].departTick;
			}
			return -1;
		}

		private void ReleaseWorker(TollWorker w)
		{
			Pawn p = w.pawn;
			if (p == null) return;
			if (p.health?.hediffSet != null)
			{
				Hediff h = p.health.hediffSet.GetFirstHediffOfDef(RimTollDefOf.RimToll_UnderContract);
				if (h != null) p.health.RemoveHediff(h);
			}
			if (p.Dead || p.Faction != Faction.OfPlayer) return;
			Faction home = FactionExists(w.origin) ? w.origin : null;
			if (home != null && (home.defeated || home.HostileTo(Faction.OfPlayer)))
			{
				Messages.Message("RimToll.MessageContractStays".Translate(p.LabelShortCap),
					new LookTargets(p), MessageTypeDefOf.PositiveEvent);
				return;
			}
			p.ownership?.UnclaimAll();
			if (p.drafter != null) p.drafter.Drafted = false;
			p.jobs?.StopAll();
			int left = DropColonyGear(p, w.arrivedWith);
			p.SetFaction(home);
			if (p.Spawned && !p.Downed && RCellFinder.TryFindBestExitSpot(p, out IntVec3 spot))
			{
				Job job = JobMaker.MakeJob(JobDefOf.Goto, spot);
				job.exitMapOnArrival = true;
				p.jobs?.StartJob(job, JobCondition.InterruptForced);
			}
			string msg = left > 0
				? "RimToll.MessageContractOverGear".Translate(p.LabelShortCap, left).Resolve()
				: "RimToll.MessageContractOver".Translate(p.LabelShortCap).Resolve();
			Messages.Message(msg, new LookTargets(p), MessageTypeDefOf.NeutralEvent);
		}

		private static bool FactionExists(Faction f)
		{
			return f != null && Find.FactionManager.AllFactionsListForReading.Contains(f);
		}

		private static bool IsColonist(Pawn p)
		{
			return p != null && p.Faction == Faction.OfPlayer;
		}

		private static void FreeRecruitedBeggars()
		{
			List<Quest> quests = Find.QuestManager.QuestsListForReading;
			for (int i = quests.Count - 1; i >= 0; i--)
			{
				Quest q = quests[i];
				if (q.State != QuestState.Ongoing || q.root == null || q.root.defName != "Beggars") continue;
				List<QuestPart> parts = q.PartsListForReading;
				bool freed = false;
				bool othersHere = false;
				for (int j = 0; j < parts.Count; j++)
				{
					if (parts[j] is QuestPart_Leave leave)
					{
						leave.pawns?.RemoveAll(IsColonist);
					}
					else if (parts[j] is QuestPart_Filter_AllPawnsDespawned gone && gone.pawns != null)
					{
						if (gone.pawns.RemoveAll(IsColonist) > 0) freed = true;
						for (int k = 0; k < gone.pawns.Count; k++)
						{
							if (gone.pawns[k] != null && gone.pawns[k].Spawned) othersHere = true;
						}
					}
				}
				if (freed && !othersHere) q.End(QuestEndOutcome.Success, sendLetter: false, playSound: false);
			}
		}

		private static List<int> GearIds(Pawn p)
		{
			var ids = new List<int>();
			if (p.apparel != null)
				foreach (Apparel a in p.apparel.WornApparel) ids.Add(a.thingIDNumber);
			if (p.equipment != null)
				foreach (ThingWithComps t in p.equipment.AllEquipmentListForReading) ids.Add(t.thingIDNumber);
			if (p.inventory != null)
				foreach (Thing t in p.inventory.innerContainer) ids.Add(t.thingIDNumber);
			return ids;
		}

		private static int DropColonyGear(Pawn p, List<int> keep)
		{
			if (keep == null || !p.Spawned) return 0;
			int count = 0;
			IntVec3 at = p.Position;
			if (p.apparel != null)
			{
				foreach (Apparel a in p.apparel.WornApparel.ToList())
				{
					if (!keep.Contains(a.thingIDNumber) && p.apparel.TryDrop(a, out _, at, forbid: false)) count++;
				}
			}
			if (p.equipment != null)
			{
				foreach (ThingWithComps t in p.equipment.AllEquipmentListForReading.ToList())
				{
					if (!keep.Contains(t.thingIDNumber) && p.equipment.TryDropEquipment(t, out _, at, forbid: false)) count++;
				}
			}
			if (p.inventory != null)
			{
				foreach (Thing t in p.inventory.innerContainer.ToList())
				{
					if (!keep.Contains(t.thingIDNumber) && p.inventory.innerContainer.TryDrop(t, at, p.Map, ThingPlaceMode.Near, out _)) count++;
				}
			}
			return count;
		}

		private void WarnContractEnding(TollWorker w)
		{
			w.warned = true;
			Pawn p = w.pawn;
			string text = "RimToll.LetterContractEndingText".Translate(p.LabelShortCap).Resolve();
			if (w.arrivedWith != null) text += "\n\n" + "RimToll.LetterContractEndingGear".Translate(p.LabelShortCap).Resolve();
			Find.LetterStack.ReceiveLetter("RimToll.LetterContractEndingLabel".Translate(p.LabelShortCap),
				text, LetterDefOf.NeutralEvent, new LookTargets(p));
		}

		public int EndContractsTomorrow()
		{
			int now = Find.TickManager.TicksGame;
			for (int i = 0; i < workers.Count; i++)
			{
				workers[i].departTick = now + 60000;
				workers[i].warned = false;
			}
			return workers.Count;
		}

		public Faction MostResentfulFaction(float minimum)
		{
			int now = Find.TickManager.TicksGame;
			Faction best = null;
			float bestValue = minimum;
			for (int i = 0; i < memories.Count; i++)
			{
				FactionTollMemory m = memories[i];
				if (m.faction == null || m.faction.defeated) continue;
				float v = m.Current(now);
				if (v >= bestValue)
				{
					bestValue = v;
					best = m.faction;
				}
			}
			return best;
		}

		public void Notify_PunitiveSent(Faction faction)
		{
			FactionTollMemory m = MemoryFor(faction, createIfMissing: false);
			if (m == null) return;
			m.resentment = 0.15f;
			m.lastTollTick = Find.TickManager.TicksGame;
		}

		private void Remember(TollCase c, float amount)
		{
			if (c.faction == null || amount <= 0f) return;
			MemoryFor(c.faction, createIfMissing: true).Add(amount, Find.TickManager.TicksGame);
		}

		public void QueueOpen(Lord lord)
		{
			if (lord != null && !pendingOpens.Contains(lord)) pendingOpens.Add(lord);
		}

		private void ProcessPendingOpens()
		{
			for (int i = pendingOpens.Count - 1; i >= 0; i--)
			{
				Lord lord = pendingOpens[i];
				pendingOpens.RemoveAt(i);
				if (lord == null || lord.Map == null || lord.ownedPawns.Count == 0) continue;
				if (lord.faction == null || lord.faction.IsPlayer) continue;
				if (lord.faction.HostileTo(Faction.OfPlayer)) continue;
				if (lord.LordJob is AI.LordJob_TollVisit) continue;
				Building booth = TollUtility.BoothFor(lord);
				if (booth == null) continue;
				Open(lord, booth);
			}
		}

		public void Open(Lord lord, Building booth)
		{
			if (lord.LordJob is LordJob_BegForItems) OpenBeggarCase(lord, booth);
			else OpenCase(lord, booth);
		}

		public void OpenBeggarCase(Lord lord, Building booth)
		{
			Pawn spokesman = TollUtility.PickPayer(lord);
			TollCase c = CreateCase(lord, booth, spokesman, TollUtility.TollFor(lord.ownedPawns), allowRecruit: false, swap: false);
			if (c == null) return;
			c.isBeggars = true;
			c.recruit = TollUtility.PickRecruit(lord, null, 1f);
			if (c.recruit == null)
			{
				cases.Remove(c);
				return;
			}
			c.recruitDays = Rand.RangeInclusive(8, 30);
			c.letterSent = true;
			int timeout = (RimTollMod.Settings?.letterHours ?? RimTollSettings.DefLetterHours) * 2500;
			c.deadlineTick = Find.TickManager.TicksGame + timeout;
			string text = "RimToll.BeggarLetterText".Translate(c.faction.Name, c.recruit.LabelShortCap, c.recruitDays);
			SendLetter(c, "RimToll.BeggarLetterLabel".Translate(c.faction.Name), text);
		}

		public void OpenArmyCase(Lord lord, Building booth, Faction target, Pawn general)
		{
			TollCase c = CreateCase(lord, booth, general, TollUtility.TollFor(lord.ownedPawns, 1200f), allowRecruit: false);
			if (c == null) return;
			c.isArmy = true;
			c.payInKind = false;
			c.targetFaction = target;
			c.pass = TollUtility.MakePass(lord, general, TollPass.Genuine, military: true);
			Approaching(c, "RimToll.MessageArmyApproaching", MessageTypeDefOf.ThreatSmall);
		}

		public void OpenCase(Lord lord, Building booth, int forgery = TollPass.Genuine)
		{
			Pawn payer = TollUtility.PickPayer(lord);
			TollCase c = CreateCase(lord, booth, payer, TollUtility.TollFor(lord.ownedPawns), allowRecruit: true);
			if (c == null) return;
			c.pass = TollUtility.MakePass(lord, payer, forgery);
			Approaching(c, "RimToll.MessageApproaching", MessageTypeDefOf.NeutralEvent);
		}

		private void Approaching(TollCase c, string key, MessageTypeDef type)
		{
			if (c.faction == null || !c.LordAlive) return;
			Messages.Message(key.Translate(c.faction.Name),
				new LookTargets(c.lord.ownedPawns[0]), type, historical: false);
		}

		public void Notify_AtBooth(int id)
		{
			TollCase c = GetCase(id);
			if (c == null || c.letterSent || c.state != TollCase.Offered) return;
			if (!c.LordAlive || !c.BoothOk) return;
			c.letterSent = true;
			int auto = RimTollMod.Settings?.AutoIndex ?? 0;
			if (auto > 0 && !c.isArmy)
			{
				DemandToll(id, auto - 1);
				return;
			}
			if (c.pass != null) MoteMaker.ThrowText(c.booth.DrawPos + new Vector3(0f, 0f, 0.8f), c.map, "RimToll.PapersAsk".Translate(), 3.9f);
			int timeout = (RimTollMod.Settings?.letterHours ?? RimTollSettings.DefLetterHours) * 2500;
			c.deadlineTick = Find.TickManager.TicksGame + timeout;
			if (c.isArmy) SendArmyLetter(c);
			else SendTollLetter(c);
		}

		private void SendTollLetter(TollCase c)
		{
			float ratio = TollUtility.StrengthRatio(c.lord.ownedPawns, c.map, c.booth.Position);
			string text = "RimToll.LetterText".Translate(c.faction.Name, TollUtility.StrengthDesc(ratio));
			string fear = TollUtility.FearDesc(TollUtility.FearAt(c.map, c.booth.Position));
			if (fear != null) text += "\n\n" + fear;
			if (c.payInKind) text += "\n\n" + "RimToll.PayInKind".Translate();
			if (c.recruit != null) text += "\n\n" + "RimToll.RecruitOffer".Translate(c.recruit.LabelShortCap, c.recruitDays);
			if (c.pass != null) text += "\n\n" + "RimToll.PassShownShort".Translate(c.pass.holderName);
			string memory = TollUtility.ResentmentDesc(ResentmentFor(c.faction));
			if (memory != null) text += "\n\n" + memory;
			SendLetter(c, "RimToll.LetterLabel".Translate(c.faction.Name), text);
		}

		private void SendArmyLetter(TollCase c)
		{
			string text = "RimToll.ArmyLetterText".Translate(c.faction.Name, c.targetFaction?.Name ?? "?",
				c.payer?.LabelShortCap ?? "?", c.lord.ownedPawns.Count);
			string fear = TollUtility.FearDesc(TollUtility.FearAt(c.map, c.booth.Position));
			if (fear != null) text += "\n\n" + fear;
			string memory = TollUtility.ResentmentDesc(ResentmentFor(c.faction));
			if (memory != null) text += "\n\n" + memory;
			SendLetter(c, "RimToll.ArmyLetterLabel".Translate(c.faction.Name), text);
		}

		private TollCase CreateCase(Lord lord, Building booth, Pawn payer, int baseAmount, bool allowRecruit, bool swap = true)
		{
			for (int i = 0; i < cases.Count; i++)
			{
				if (cases[i].lord == lord) return null;
			}
			if (payer == null || baseAmount <= 0 || lord.faction == null) return null;
			float capacity = TollUtility.PayCapacity(lord.ownedPawns, out int purse);
			bool inKind = purse < baseAmount && capacity - purse >= baseAmount * 0.5f && Rand.Chance(0.35f);
			int timeout = (RimTollMod.Settings?.letterHours ?? RimTollSettings.DefLetterHours) * 2500;
			var c = new TollCase
			{
				id = nextId++,
				state = TollCase.Offered,
				lord = lord,
				map = lord.Map,
				faction = lord.faction,
				booth = booth,
				originalJob = lord.LordJob,
				payer = payer,
				entry = payer.Position,
				baseAmount = baseAmount,
				amount = baseAmount,
				payInKind = inKind,
				recruit = allowRecruit && RecruitAllowed()
					? TollUtility.PickRecruit(lord, payer, purse < baseAmount ? 0.08f : 0.03f)
					: null,
				recruitDays = Rand.RangeInclusive(5, 30),
				deadlineTick = Find.TickManager.TicksGame + timeout,
			};
			if (c.recruit != null) lastRecruitOfferTick = Find.TickManager.TicksGame;
			cases.Add(c);
			if (swap) pendingSwaps.Add(c.id);
			return c;
		}

		private void SendLetter(TollCase c, string label, string text)
		{
			int timeout = Mathf.Max(1, c.deadlineTick - Find.TickManager.TicksGame);
			LookTargets targets = c.LordAlive
				? new LookTargets(c.lord.ownedPawns.Cast<Thing>())
				: new LookTargets(c.booth);
			var letter = (ChoiceLetter_TollDemand)LetterMaker.MakeLetter(label, text,
				RimTollDefOf.RimToll_TollDemand, targets, c.faction);
			letter.caseId = c.id;
			letter.StartTimeout(timeout);
			Find.LetterStack.ReceiveLetter(letter);
		}

		private void TrySwapLord(TollCase c)
		{
			if (c == null) return;
			if (!c.LordAlive || !c.BoothOk || c.lord.LordJob is LordJob_TollVisit)
			{
				return;
			}
			Lord old = c.lord;
			Map map = old.Map;
			if (map == null) return;
			IntVec3 dest = TollUtility.OriginalDest(old);
			IntVec3 waitSpot = TollUtility.FindWaitSpot(c.booth, old.ownedPawns[0].Position, map);
			if (dest.IsValid && old.LordJob is LordJob_TravelAndExit)
			{
				IntVec3 through = TollUtility.DestThroughGate(c.booth, waitSpot, dest, map, c.entry);
				if (through != dest)
				{
					try
					{
						TollUtility.SetTravelDest(old.LordJob, through);
						dest = through;
					}
					catch (System.Exception e)
					{
						Log.WarningOnce("[RimToll] Could not move a group's exit behind the barrier: " + e.Message, 77120432);
					}
				}
			}
			List<Pawn> pawns = old.ownedPawns.ToList();
			old.RemoveAllPawns();
			map.lordManager.RemoveLord(old);
			c.lord = LordMaker.MakeNewLord(c.faction, new LordJob_TollVisit(c.id, waitSpot, dest), map, pawns);
			map.reachability.ClearCache();
		}

		public void DemandToll(int id, int level)
		{
			TollCase c = GetCase(id);
			if (c == null) return;
			RemoveLetterFor(id);
			EnsureSwapped(c);
			if (!c.LordAlive || !c.BoothOk)
			{
				CancelCase(c);
				return;
			}
			if (!TollUtility.PayerOk(c.payer, c.lord))
			{
				c.payer = TollUtility.PickPayer(c.lord);
				if (c.payer == null)
				{
					CancelCase(c);
					return;
				}
			}
			c.demandLevel = level;
			c.amount = TollUtility.AmountForLevel(c.baseAmount, level);
			float ratio = TollUtility.StrengthRatio(c.lord.ownedPawns, c.map, c.booth?.Position ?? IntVec3.Invalid);
			int goodwill = c.faction?.PlayerGoodwill ?? 0;
			float resentment = ResentmentFor(c.faction);
			c.fear = TollUtility.FearAt(c.map, c.booth?.Position ?? IntVec3.Invalid);
			switch (TollUtility.DecideDemand(level, ratio, goodwill, resentment, c.fear))
			{
				case TollReaction.Pay:
					c.state = TollCase.Paying;
					if (c.lord.LordJob is LordJob_TollVisit)
					{
						c.lord.CurLordToil?.UpdateAllDuties();
						c.payer.jobs?.EndCurrentJob(JobCondition.InterruptForced);
					}
					break;
				case TollReaction.TurnBack:
					Announce(c, "RimToll.MessageRefusedPrice");
					Sour(c, Mathf.RoundToInt(3 + level * 2 + resentment * 3f), RimTollDefOf.RimToll_Overcharged);
					Remember(c, 0.25f);
					ArmyOutcome(c, crossed: false, targetDelta: 10, armyDelta: 0);
					CancelCase(c, restore: false);
					break;
				default:
					Announce(c, "RimToll.MessageForcedPrice");
					ArmyOutcome(c, crossed: true, targetDelta: -8, armyDelta: 0);
					ForgedSlipsThrough(c);
					ForceGate(c);
					CancelCase(c);
					break;
			}
		}

		public void RefusePassage(int id)
		{
			TollCase c = GetCase(id);
			if (c == null) return;
			RemoveLetterFor(id);
			EnsureSwapped(c);
			if (!c.LordAlive)
			{
				CancelCase(c);
				return;
			}
			float ratio = TollUtility.StrengthRatio(c.lord.ownedPawns, c.map, c.booth?.Position ?? IntVec3.Invalid);
			float fear = TollUtility.FearAt(c.map, c.booth?.Position ?? IntVec3.Invalid);
			if (TollUtility.DecideRefusal(ratio, fear) == TollReaction.Force)
			{
				Announce(c, "RimToll.MessageForcedBarrier");
				ArmyOutcome(c, crossed: true, targetDelta: -8, armyDelta: 0);
				ForgedSlipsThrough(c);
				ForceGate(c);
				CancelCase(c);
				return;
			}
			Announce(c, "RimToll.MessageTurnedAway");
			Sour(c, Mathf.RoundToInt(8 + ResentmentFor(c.faction) * 3f), RimTollDefOf.RimToll_TurnedAway);
			Remember(c, 0.3f);
			ArmyOutcome(c, crossed: false, targetDelta: 10, armyDelta: 0);
			CancelCase(c, restore: false);
		}

		public void AcceptRecruit(int id)
		{
			TollCase c = GetCase(id);
			if (c == null) return;
			RemoveLetterFor(id);
			EnsureSwapped(c);
			Pawn joiner = c.recruit;
			if (joiner == null || joiner.Dead || !joiner.Spawned || joiner.Faction == Faction.OfPlayer)
			{
				CancelCase(c);
				return;
			}
			Faction origin = joiner.Faction;
			joiner.jobs?.StopAll();
			joiner.GetLord()?.Notify_PawnLost(joiner, PawnLostCondition.LeftVoluntarily);
			joiner.SetFaction(Faction.OfPlayer);
			if (c.isBeggars) FreeRecruitedBeggars();
			joiner.ClearMind_NewTemp(ifLayingKeepLaying: false, clearInspiration: false);
			int days = Mathf.Max(1, c.recruitDays);
			workers.Add(new TollWorker
			{
				pawn = joiner,
				origin = origin,
				departTick = Find.TickManager.TicksGame + days * 60000,
				arrivedWith = GearIds(joiner),
			});
			if (RimTollDefOf.RimToll_UnderContract != null && joiner.health?.hediffSet != null
				&& !joiner.health.hediffSet.HasHediff(RimTollDefOf.RimToll_UnderContract))
			{
				joiner.health.AddHediff(RimTollDefOf.RimToll_UnderContract);
			}
			Messages.Message("RimToll.MessageRecruited".Translate(joiner.LabelShortCap, days),
				new LookTargets(joiner), MessageTypeDefOf.PositiveEvent);
			if (!c.isBeggars) c.gate = TollUtility.OpenBarriers(c);
			CancelCase(c);
		}

		public void AccusePass(int id)
		{
			TollCase c = GetCase(id);
			if (c == null) return;
			RemoveLetterFor(id);
			EnsureSwapped(c);
			if (c.pass != null && c.pass.Forged)
			{
				int loot = DropTheirPacks(c);
				string key = loot > 0 ? "RimToll.MessageUnmasked" : "RimToll.MessageUnmaskedEmpty";
				string text = key.Translate(loot).ToString() + " "
					+ ("RimToll.Reveal" + c.pass.forgery).Translate();
				Messages.Message(text, new LookTargets(c.booth), MessageTypeDefOf.PositiveEvent);
				CancelCase(c, restore: false);
				return;
			}
			Announce(c, "RimToll.MessageWronglyAccused");
			Sour(c, 12, RimTollDefOf.RimToll_Accused);
			Remember(c, 0.35f);
			ArmyOutcome(c, crossed: false, targetDelta: 10, armyDelta: 0);
			CancelCase(c, restore: false);
		}

		public void LetPass(int id)
		{
			TollCase c = GetCase(id);
			if (c == null) return;
			RemoveLetterFor(id);
			if (c.isBeggars)
			{
				CancelCase(c);
				return;
			}
			ArmyOutcome(c, crossed: true, targetDelta: -15, armyDelta: 8);
			if (!c.isArmy) Thank(c);
			ForgedSlipsThrough(c);
			c.gate = TollUtility.OpenBarriers(c);
			CancelCase(c);
		}

		public void PostWanted(TollWanted w)
		{
			wanted = w;
			string kind = w.deserters ? "Deserter" : "Wanted";
			string body = ("RimToll." + kind + "Text").Translate(w.issuer.Name, w.name, w.bounty, IncidentWorker_WantedNotice.ValidDays);
			if (w.warhead) body += "\n\n" + "RimToll.DeserterWarheadWarning".Translate();
			var letter = (ChoiceLetter_TollWanted)LetterMaker.MakeLetter(("RimToll." + kind + "Label").Translate(w.name),
				body, RimTollDefOf.RimToll_WantedLetter, w.issuer);
			letter.StartTimeout(Mathf.Max(1, w.expireTick - Find.TickManager.TicksGame));
			Find.LetterStack.ReceiveLetter(letter);
			if (Prefs.DevMode)
			{
				Log.Message("[RimToll] Notice from " + w.issuer.Name + " for " + w.name + ": deserters " + w.deserters
					+ ", warhead " + w.warhead + ", bounty " + w.bounty + ", group due in "
					+ ((w.arriveTick - Find.TickManager.TicksGame) / 2500f).ToString("F1") + " h.");
			}
		}

		public void Notify_WantedArrived(Lord lord)
		{
			if (wanted == null) return;
			wanted.state = TollWanted.Arrived;
			bool stopped = false;
			for (int i = 0; i < cases.Count; i++)
			{
				TollCase c = cases[i];
				if (c.lord != lord) continue;
				stopped = true;
				wanted.post = c.booth;
				if (c.recruit == wanted.pawn) c.recruit = null;
				if (c.payer == wanted.pawn)
				{
					Pawn other = lord.ownedPawns.FirstOrDefault(p => p != wanted.pawn && p.RaceProps.Humanlike);
					if (other != null)
					{
						c.payer = other;
						c.pass = TollUtility.MakePass(lord, other, TollPass.Genuine);
					}
				}
			}
			if (Prefs.DevMode)
			{
				Log.Message("[RimToll] Wanted group on the map: " + lord.ownedPawns.Count + " people under the colours of "
					+ (lord.faction?.Name ?? "?") + ", deserters " + wanted.deserters + ", warhead " + wanted.warhead
					+ ", stopped at a post " + stopped + ".");
			}
			if (!stopped) ArmStrike(lord.ownedPawns, UnstoppedStrikeTicks);
		}

		private static void WearIfDefined(Pawn p, string defName)
		{
			ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
			if (def == null || !def.IsApparel || p.apparel == null) return;
			if (!ApparelUtility.HasPartsToWear(p, def)) return;
			ThingDef stuff = def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null;
			if (ThingMaker.MakeThing(def, stuff) is Apparel piece) p.apparel.Wear(piece, dropReplacedApparel: false);
		}

		private static Faction StrikeFaction()
		{
			FactionDef def = DefDatabase<FactionDef>.GetNamedSilentFail(DeserterFactionDef);
			Faction deserters = def != null ? Find.FactionManager.FirstFactionOfDef(def) : null;
			if (deserters != null && !deserters.defeated && deserters.HostileTo(Faction.OfPlayer)) return deserters;
			return Faction.OfAncientsHostile;
		}

		private void ArmStrike(List<Pawn> pawns, int delay)
		{
			TollWanted w = wanted;
			if (w == null || !w.deserters || w.state != TollWanted.Arrived || w.strikeTick >= 0) return;
			if (pawns == null || !pawns.Contains(w.pawn)) return;
			w.strikeTick = Find.TickManager.TicksGame + delay;
			if (Prefs.DevMode) Log.Message("[RimToll] The deserters are past the toll: they strike in about " + delay + " ticks.");
		}

		private void Strike(TollWanted w)
		{
			Map map = w.map;
			Lord old = w.pawn.GetLord();
			List<Pawn> band = old != null ? old.ownedPawns.ToList() : new List<Pawn> { w.pawn };
			band.RemoveAll(p => p == null || !p.Spawned || p.Dead || p.Map != map);
			CloseWanted(null);
			if (band.Count == 0) return;
			Faction hostile = StrikeFaction();
			if (hostile == null) return;
			for (int i = 0; i < band.Count; i++)
			{
				band[i].SetFaction(hostile);
				WearIfDefined(band[i], DeserterArmorDef);
				WearIfDefined(band[i], DeserterHelmetDef);
			}
			int count = band.Count >= 2 ? Mathf.Max(1, band.Count / 3) : 0;
			List<Pawn> bombers = band.Where(p => p != w.pawn).InRandomOrder().Take(count).ToList();
			List<Pawn> armed = band.Where(p => !bombers.Contains(p)).ToList();
			if (armed.Count > 0)
			{
				LordMaker.MakeNewLord(hostile, new LordJob_AssaultColony(hostile, canKidnap: false, canTimeoutOrFlee: true,
					sappers: false, useAvoidGridSmart: false, canSteal: false), map, armed);
			}
			if (bombers.Count > 0) LordMaker.MakeNewLord(hostile, new LordJob_TollKamikaze(), map, bombers);
			bool carried = w.warhead && bombers.Count > 0;
			for (int i = 0; i < bombers.Count; i++)
			{
				HediffDef load = carried && i == 0 ? RimTollDefOf.RimToll_Warhead : RimTollDefOf.RimToll_BombVest;
				if (load != null) bombers[i].health?.AddHediff(load);
			}
			if (carried) WearIfDefined(bombers[0], Jobs.JobDriver_Kamikaze.BombPackDef);
			bool planted = w.post != null && w.post.Spawned && w.post.Map == map;
			if (planted) GenExplosion.DoExplosion(w.post.Position, map, Jobs.JobDriver_Kamikaze.BlastRadius, DamageDefOf.Bomb, null);
			string text = "RimToll.DeserterStrikeText".Translate(w.issuer?.Name ?? "?", w.name);
			if (planted) text += "\n\n" + "RimToll.DeserterStrikeBomb".Translate();
			if (bombers.Count > 0) text += "\n\n" + "RimToll.DeserterStrikeKamikaze".Translate();
			if (carried) text += "\n\n" + "RimToll.DeserterStrikeWarhead".Translate(bombers[0].LabelShortCap);
			if (Prefs.DevMode)
			{
				Log.Message("[RimToll] Deserters strike: " + armed.Count + " armed, " + bombers.Count + " runners, warhead carried "
					+ carried + ", bomb at the post " + planted + ".");
			}
			Find.LetterStack.ReceiveLetter("RimToll.DeserterStrikeLabel".Translate(), text,
				LetterDefOf.ThreatBig, new LookTargets(band.Cast<Thing>()));
			Find.TickManager.slower.SignalForceNormalSpeedShort();
		}

		public void BringWantedNow()
		{
			if (wanted != null && wanted.state == TollWanted.Pending) wanted.arriveTick = Find.TickManager.TicksGame;
		}

		public void ArrestWanted(int id)
		{
			TollCase c = GetCase(id);
			if (c == null) return;
			RemoveLetterFor(id);
			EnsureSwapped(c);
			if (!c.LordAlive || !c.BoothOk)
			{
				CancelCase(c);
				return;
			}
			TollWanted w = wanted;
			if (w == null || !w.OnRoad || !c.lord.ownedPawns.Contains(w.pawn))
			{
				Announce(c, "RimToll.MessageWantedWrong");
				Sour(c, 10, RimTollDefOf.RimToll_WrongArrest);
				Remember(c, 0.3f);
				ArmyOutcome(c, crossed: false, targetDelta: 10, armyDelta: 0);
				CancelCase(c, restore: false);
				return;
			}
			List<Pawn> held = w.deserters ? c.lord.ownedPawns.ToList() : new List<Pawn> { w.pawn };
			CloseWanted(null);
			for (int i = 0; i < held.Count; i++)
			{
				if (held[i].Spawned) held[i].ExitMap(false, Rot4.Invalid);
			}
			if (held.Contains(c.recruit)) c.recruit = null;
			if (held.Contains(c.payer)) c.payer = c.LordAlive ? TollUtility.PickPayer(c.lord) : null;
			int left = w.bounty;
			while (left > 0)
			{
				Thing coin = ThingMaker.MakeThing(ThingDefOf.Silver);
				coin.stackCount = Mathf.Min(left, coin.def.stackLimit);
				left -= coin.stackCount;
				GenPlace.TryPlaceThing(coin, c.booth.Position, c.map, ThingPlaceMode.Near);
			}
			RimTollDefOf.Silver_Drop?.PlayOneShot(new TargetInfo(c.booth.Position, c.map));
			if (FactionExists(w.issuer))
			{
				w.issuer.TryAffectGoodwillWith(Faction.OfPlayer, w.deserters ? 12 : 8, canSendMessage: true,
					canSendHostilityLetter: false, RimTollDefOf.RimToll_FugitiveCaught);
			}
			string caught = w.deserters ? "RimToll.MessageDesertersCaught" : "RimToll.MessageWantedCaught";
			Messages.Message(caught.Translate(w.name, w.issuer?.Name ?? "?", w.bounty),
				new LookTargets(c.booth), MessageTypeDefOf.PositiveEvent);
			if (c.LordAlive) c.gate = TollUtility.OpenBarriers(c);
			CancelCase(c);
		}

		private void CloseWanted(string messageKey)
		{
			TollWanted w = wanted;
			wanted = null;
			if (w == null) return;
			if (Prefs.DevMode) Log.Message("[RimToll] Notice for " + w.name + " closed" + (messageKey != null ? " (" + messageKey + ")." : "."));
			ChoiceLetter_TollWanted letter = Find.LetterStack.LettersListForReading
				.OfType<ChoiceLetter_TollWanted>().FirstOrDefault();
			if (letter != null) Find.LetterStack.RemoveLetter(letter);
			Find.WindowStack.TryRemove(typeof(UI.Dialog_TollWanted));
			if (w.state == TollWanted.Pending && w.pawn != null && !w.pawn.Destroyed && Find.WorldPawns.Contains(w.pawn))
			{
				Find.WorldPawns.RemoveAndDiscardPawnViaGC(w.pawn);
			}
			if (messageKey != null)
			{
				Messages.Message(messageKey.Translate(w.name, w.issuer?.Name ?? "?"), MessageTypeDefOf.NeutralEvent);
			}
		}

		private void CheckWanted(int now)
		{
			TollWanted w = wanted;
			if (w == null) return;
			if (w.pawn == null || w.map == null || !Find.Maps.Contains(w.map) || !FactionExists(w.issuer))
			{
				CloseWanted(null);
				return;
			}
			if (w.state == TollWanted.Arrived)
			{
				if (!w.OnRoad) CloseWanted(w.deserters ? "RimToll.MessageDesertersGone" : "RimToll.MessageWantedGone");
				else if (w.strikeTick >= 0 && now >= w.strikeTick) Strike(w);
				return;
			}
			if (w.pawn.Destroyed || w.pawn.Dead)
			{
				CloseWanted(null);
				return;
			}
			if (now >= w.arriveTick && IncidentWorker_WantedNotice.TryArrive(w)) return;
			if (now >= w.expireTick) CloseWanted("RimToll.MessageWantedLapsed");
		}

		private void CheckLevy(int now)
		{
			if (levy != null && now >= levy.deadlineTick) AnswerLevy(TollLevy.Refuse);
		}

		public int SilverInStorage(Map map)
		{
			if (map == null) return 0;
			int total = 0;
			List<Thing> stacks = StoredSilver(map);
			for (int i = 0; i < stacks.Count; i++) total += stacks[i].stackCount;
			return total;
		}

		private static List<Thing> StoredSilver(Map map)
		{
			var stacks = new List<Thing>();
			List<SlotGroup> groups = map.haulDestinationManager.AllGroupsListForReading;
			for (int i = 0; i < groups.Count; i++)
			{
				foreach (Thing t in groups[i].HeldThings)
				{
					if (t.def == ThingDefOf.Silver && !stacks.Contains(t)) stacks.Add(t);
				}
			}
			return stacks;
		}

		private static void TakeSilver(Map map, int amount)
		{
			List<Thing> stacks = StoredSilver(map);
			for (int i = 0; i < stacks.Count && amount > 0; i++)
			{
				int take = Mathf.Min(stacks[i].stackCount, amount);
				stacks[i].SplitOff(take).Destroy();
				amount -= take;
			}
		}

		public void DemandLevy(TollLevy l)
		{
			levy = l;
			levyBase = totalCollected;
			Thing post = l.map.listerThings.ThingsOfDef(RimTollDefOf.RimToll_TollBooth).FirstOrDefault(t => t.Spawned);
			var letter = (ChoiceLetter_TollLevy)LetterMaker.MakeLetter("RimToll.LevyLabel".Translate(l.faction.Name),
				"RimToll.LevyText".Translate(l.faction.Name, l.collected, l.amount, l.Half),
				RimTollDefOf.RimToll_LevyLetter, post != null ? new LookTargets(post) : null, l.faction);
			letter.StartTimeout(Mathf.Max(1, l.deadlineTick - Find.TickManager.TicksGame));
			Find.LetterStack.ReceiveLetter(letter);
		}

		public void AnswerLevy(int choice)
		{
			TollLevy l = levy;
			if (l == null) return;
			if (!FactionExists(l.faction) || l.map == null || !Find.Maps.Contains(l.map))
			{
				CloseLevy();
				return;
			}
			int due = choice == TollLevy.PayFull ? l.amount : (choice == TollLevy.PayHalf ? l.Half : 0);
			if (due > 0 && SilverInStorage(l.map) < due)
			{
				Messages.Message("RimToll.LevyNoSilver".Translate(SilverInStorage(l.map)), MessageTypeDefOf.RejectInput, historical: false);
				return;
			}
			CloseLevy();
			if (due > 0) TakeSilver(l.map, due);
			int now = Find.TickManager.TicksGame;
			Faction f = l.faction;
			switch (choice)
			{
				case TollLevy.PayFull:
					f.TryAffectGoodwillWith(Faction.OfPlayer, 5, canSendMessage: true,
						canSendHostilityLetter: false, RimTollDefOf.RimToll_LevyPaid);
					Messages.Message("RimToll.MessageLevyPaid".Translate(f.Name, due), MessageTypeDefOf.NeutralEvent);
					break;
				case TollLevy.PayHalf:
					f.TryAffectGoodwillWith(Faction.OfPlayer, -8, canSendMessage: true,
						canSendHostilityLetter: true, RimTollDefOf.RimToll_LevyShorted);
					Messages.Message("RimToll.MessageLevyHalf".Translate(f.Name, due), MessageTypeDefOf.NeutralEvent);
					break;
				default:
					f.TryAffectGoodwillWith(Faction.OfPlayer, -15, canSendMessage: true,
						canSendHostilityLetter: true, RimTollDefOf.RimToll_LevyRefused);
					MemoryFor(f, createIfMissing: true).Add(0.5f, now);
					Messages.Message("RimToll.MessageLevyRefused".Translate(f.Name), MessageTypeDefOf.NeutralEvent);
					break;
			}
		}

		private void CloseLevy()
		{
			levy = null;
			ChoiceLetter_TollLevy letter = Find.LetterStack.LettersListForReading
				.OfType<ChoiceLetter_TollLevy>().FirstOrDefault();
			if (letter != null) Find.LetterStack.RemoveLetter(letter);
		}

		private void Thank(TollCase c)
		{
			if (c.faction == null) return;
			FactionTollMemory m = MemoryFor(c.faction, createIfMissing: false);
			int now = Find.TickManager.TicksGame;
			float resentment = m?.Current(now) ?? 0f;
			if (m != null && resentment > 0f) m.Add(-0.2f, now);
			if (c.faction.PlayerGoodwill >= 90) return;
			int gain = resentment > 0.5f ? 1 : 2;
			c.faction.TryAffectGoodwillWith(Faction.OfPlayer, gain, canSendMessage: true,
				canSendHostilityLetter: false, RimTollDefOf.RimToll_WavedThrough);
		}

		private int DropTheirPacks(TollCase c)
		{
			if (!c.LordAlive || !c.BoothOk) return 0;
			int worth = 0;
			List<Pawn> pawns = c.lord.ownedPawns;
			for (int i = 0; i < pawns.Count; i++)
			{
				ThingOwner inv = pawns[i]?.inventory?.innerContainer;
				if (inv == null) continue;
				List<Thing> carried = inv.ToList();
				for (int j = 0; j < carried.Count; j++)
				{
					Thing t = carried[j];
					if (!TollUtility.Tradeable(t)) continue;
					Thing split = inv.Take(t, t.stackCount);
					if (split == null) continue;
					worth += Mathf.RoundToInt(split.MarketValue * split.stackCount);
					GenPlace.TryPlaceThing(split, c.booth.Position, c.map, ThingPlaceMode.Near);
				}
			}
			return worth;
		}

		private void ForgedSlipsThrough(TollCase c)
		{
			if (c.pass == null || !c.pass.Forged || c.map == null) return;
			threats.Add(new TollThreat
			{
				map = c.map,
				cover = c.faction,
				fireTick = Find.TickManager.TicksGame + Rand.Range(90000, 210000),
			});
		}

		public int ForceThreatsNow()
		{
			int fired = 0;
			for (int i = threats.Count - 1; i >= 0; i--)
			{
				FireThreat(threats[i]);
				threats.RemoveAt(i);
				fired++;
			}
			return fired;
		}

		private void FireThreat(TollThreat t)
		{
			if (t.map == null || !Find.Maps.Contains(t.map)) return;
			IncidentParms parms = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.ThreatBig, t.map);
			parms.forced = true;
			if (!IncidentDefOf.RaidEnemy.Worker.TryExecute(parms)) return;
			Messages.Message("RimToll.MessageBetrayed".Translate(t.cover?.Name ?? "?"),
				MessageTypeDefOf.ThreatBig);
		}

		private void EnsureSwapped(TollCase c)
		{
			if (!pendingSwaps.Contains(c.id)) return;
			pendingSwaps.Remove(c.id);
			TrySwapLord(c);
		}

		private void Announce(TollCase c, string key)
		{
			if (c.faction == null) return;
			LookTargets targets = c.LordAlive ? new LookTargets(c.lord.ownedPawns[0]) : null;
			Messages.Message(key.Translate(c.faction.Name), targets, MessageTypeDefOf.NeutralEvent);
		}

		private void ArmyOutcome(TollCase c, bool crossed, int targetDelta, int armyDelta)
		{
			if (!c.isArmy) return;
			if (armyDelta != 0)
			{
				c.faction?.TryAffectGoodwillWith(Faction.OfPlayer, armyDelta, canSendMessage: true,
					canSendHostilityLetter: true, RimTollDefOf.RimToll_ArmyPassage);
			}
			if (c.targetFaction == null || targetDelta == 0) return;
			c.targetFaction.TryAffectGoodwillWith(Faction.OfPlayer, targetDelta, canSendMessage: true,
				canSendHostilityLetter: true, RimTollDefOf.RimToll_ArmyPassage);
			Messages.Message((crossed ? "RimToll.MessageArmyCrossed" : "RimToll.MessageArmyStopped")
				.Translate(c.targetFaction.Name, c.faction?.Name ?? "?"), MessageTypeDefOf.NeutralEvent);
		}

		private void Sour(TollCase c, int amount, HistoryEventDef reason)
		{
			c.faction?.TryAffectGoodwillWith(Faction.OfPlayer, -amount, canSendMessage: true,
				canSendHostilityLetter: true, reason);
		}

		private void CancelCase(TollCase c, bool restore = true)
		{
			pendingSwaps.Remove(c.id);
			if (!c.LordAlive || !(c.lord.LordJob is LordJob_TollVisit))
			{
				cases.Remove(c);
				return;
			}
			if (!restore)
			{
				cases.Remove(c);
				c.lord.ReceiveMemo(LordJob_TollVisit.MemoTurnBack);
				return;
			}
			c.state = TollCase.Done;
			c.lord.CurLordToil?.UpdateAllDuties();
			if (c.gate != null && c.gate.Spawned && !c.gate.LogAside)
			{
				c.gateDeadline = Find.TickManager.TicksGame + (c.forced ? ForceWaitTicks : GateWaitTicks);
				if (!gateWaits.Contains(c.id)) gateWaits.Add(c.id);
				return;
			}
			if (!pendingRestores.Contains(c.id)) pendingRestores.Add(c.id);
		}

		private void ForceGate(TollCase c)
		{
			c.gate = TollUtility.ForceBarrier(c);
			c.forced = c.gate != null;
		}

		private void CheckGateWaits(int now)
		{
			for (int i = gateWaits.Count - 1; i >= 0; i--)
			{
				TollCase c = GetCase(gateWaits[i]);
				bool gateShut = c != null && c.gate != null && c.gate.Spawned && !c.gate.LogAside;
				if (gateShut && c.LordAlive && now < c.gateDeadline) continue;
				if (gateShut && c.forced && c.LordAlive && c.gate.Blocking) c.gate.GiveWay();
				if (c != null && !pendingRestores.Contains(c.id)) pendingRestores.Add(c.id);
				gateWaits.RemoveAt(i);
			}
		}

		private void RememberExit(TollCase c, List<Pawn> pawns)
		{
			int route = TollUtility.EntryRoute(c.booth, c.entry);
			if (route < 0) return;
			for (int i = 0; i < pawns.Count; i++)
			{
				Pawn p = pawns[i];
				exits.RemoveAll(e => e.pawn == p);
				exits.Add(new TollExit { pawn = p, booth = c.booth, route = route });
			}
			if (Prefs.DevMode)
			{
				Log.Message("[RimToll] Group from " + (c.faction?.Name ?? "?") + " came in at " + c.entry + " and will leave by "
					+ (route > 0 ? "way out " + route : "a marked way out") + ".");
			}
		}

		private void PruneExits()
		{
			exits.RemoveAll(e => e == null || e.pawn == null || !e.pawn.Spawned || e.pawn.Dead || e.booth == null || !e.booth.Spawned);
		}

		public IntVec3 ExitFor(Pawn pawn)
		{
			if (exits.Count == 0 || pawn == null) return IntVec3.Invalid;
			TollExit found = null;
			for (int i = 0; i < exits.Count && found == null; i++)
			{
				if (exits[i].pawn == pawn) found = exits[i];
			}
			if (found == null) return IntVec3.Invalid;
			if (pawn.Faction == null || pawn.Faction.IsPlayer || pawn.HostileTo(Faction.OfPlayer) || pawn.IsPrisoner) return IntVec3.Invalid;
			return TollUtility.WayOutFor(pawn, found.booth as Building_TollBooth, found.route);
		}

		private void RestoreLord(TollCase c)
		{
			if (c == null) return;
			cases.Remove(c);
			if (!c.LordAlive || !(c.lord.LordJob is LordJob_TollVisit)) return;
			Lord old = c.lord;
			Map map = old.Map;
			if (c.originalJob == null || map == null)
			{
				ArmStrike(old.ownedPawns, PassedStrikeTicks);
				old.ReceiveMemo(LordJob_TollVisit.MemoAborted);
				return;
			}
			List<Pawn> pawns = old.ownedPawns.ToList();
			if (!(c.originalJob is LordJob_TravelAndExit)) RememberExit(c, pawns);
			old.RemoveAllPawns();
			map.lordManager.RemoveLord(old);
			SuppressPatch = true;
			try
			{
				LordMaker.MakeNewLord(c.faction, c.originalJob, map, pawns);
			}
			finally
			{
				SuppressPatch = false;
			}
			map.reachability.ClearCache();
			ArmStrike(pawns, PassedStrikeTicks);
		}

		public void Notify_TollPaid(int id)
		{
			TollCase c = GetCase(id);
			if (c == null || c.state != TollCase.Paying) return;
			Messages.Message((c.payInKind ? "RimToll.MessagePaidInKind" : "RimToll.MessagePaid")
					.Translate(c.faction?.Name ?? "?", c.amount),
				new LookTargets(c.booth), MessageTypeDefOf.PositiveEvent);
			float resentment = ResentmentFor(c.faction);
			int malus = Mathf.RoundToInt(c.demandLevel * 1.5f + resentment * 4f);
			if (malus > 0) Sour(c, malus, RimTollDefOf.RimToll_Tolled);
			Remember(c, 0.08f + c.demandLevel * 0.14f + c.fear * 0.15f);
			totalCollected += c.amount;
			FactionTollMemory m = MemoryFor(c.faction, createIfMissing: false);
			if (m != null)
			{
				m.totalPaid += c.amount;
				m.timesTolled++;
			}
			ArmyOutcome(c, crossed: true, targetDelta: -8, armyDelta: 0);
			ForgedSlipsThrough(c);
			c.gate = TollUtility.OpenBarriers(c);
			CancelCase(c);
		}

		public void Notify_BoothSuspended(Building booth)
		{
			for (int i = cases.Count - 1; i >= 0; i--)
			{
				TollCase c = cases[i];
				if (c.booth != booth || c.state == TollCase.Done) continue;
				RemoveLetterFor(c.id);
				CancelCase(c);
			}
		}

		public void Notify_BoothRemoved(Building booth)
		{
			for (int i = cases.Count - 1; i >= 0; i--)
			{
				TollCase c = cases[i];
				if (c.booth != booth) continue;
				RemoveLetterFor(c.id);
				if (c.state != TollCase.Done)
				{
					CancelCase(c);
					continue;
				}
				gateWaits.Remove(c.id);
				if (!pendingRestores.Contains(c.id)) pendingRestores.Add(c.id);
			}
		}

		public void Notify_TollAborted(int id)
		{
			TollCase c = GetCase(id);
			if (c == null) return;
			RemoveLetterFor(id);
			if (c.faction != null && c.letterSent)
			{
				Messages.Message("RimToll.MessageAborted".Translate(c.faction.Name), MessageTypeDefOf.NeutralEvent);
			}
			if (c.LordAlive) ArmStrike(c.lord.ownedPawns, PassedStrikeTicks);
			cases.Remove(c);
		}

		public override void GameComponentOnGUI()
		{
			if (Event.current.type != EventType.Repaint) return;
			if (Current.ProgramState != ProgramState.Playing || RimWorld.Planet.WorldRendererUtility.WorldRendered) return;
			Map map = Find.CurrentMap;
			if (map == null) return;
			Buildings.Building_TollBooth post = null;
			List<object> selected = Find.Selector.SelectedObjectsListForReading;
			for (int i = 0; i < selected.Count && post == null; i++) post = selected[i] as Buildings.Building_TollBooth;
			if (post == null && Find.DesignatorManager.SelectedDesignator is UI.Designator_TollTerritory tool) post = tool.Post;
			if (post != null && post.Spawned && post.Map == map) post.DrawZoneLabels();
		}

		public override void GameComponentTick()
		{
			if (pendingOpens.Count > 0) ProcessPendingOpens();
			if (pendingSwaps.Count > 0)
			{
				for (int i = 0; i < pendingSwaps.Count; i++)
				{
					TrySwapLord(GetCase(pendingSwaps[i]));
				}
				pendingSwaps.Clear();
			}
			if (pendingRestores.Count > 0)
			{
				for (int i = 0; i < pendingRestores.Count; i++)
				{
					RestoreLord(GetCase(pendingRestores[i]));
				}
				pendingRestores.Clear();
			}
			int now = Find.TickManager.TicksGame;
			if (gateWaits.Count > 0 && now % GateCheckInterval == 0) CheckGateWaits(now);
			if (now % CheckInterval != 0) return;
			if (exits.Count > 0) PruneExits();
			for (int i = threats.Count - 1; i >= 0; i--)
			{
				if (now < threats[i].fireTick) continue;
				FireThreat(threats[i]);
				threats.RemoveAt(i);
			}
			for (int i = workers.Count - 1; i >= 0; i--)
			{
				TollWorker w = workers[i];
				if (!w.Valid) { workers.RemoveAt(i); continue; }
				if (!FactionExists(w.origin)) w.origin = null;
				if (!w.warned && now >= w.departTick - 60000) WarnContractEnding(w);
				if (now >= w.departTick)
				{
					if (!w.pawn.Spawned) continue;
					ReleaseWorker(w);
					workers.RemoveAt(i);
				}
			}
			CheckWanted(now);
			CheckLevy(now);
			if (cases.Count == 0) return;
			for (int i = cases.Count - 1; i >= 0; i--)
			{
				TollCase c = cases[i];
				if (c.state == TollCase.Done) continue;
				if (!c.LordAlive || !c.BoothOk)
				{
					RemoveLetterFor(c.id);
					CancelCase(c);
				}
				else if (c.state == TollCase.Offered && c.letterSent && now >= c.deadlineTick)
				{
					LetPass(c.id);
				}
			}
		}

		private void RemoveLetterFor(int id)
		{
			ChoiceLetter_TollDemand letter = Find.LetterStack.LettersListForReading
				.OfType<ChoiceLetter_TollDemand>().FirstOrDefault(l => l.caseId == id);
			if (letter != null) Find.LetterStack.RemoveLetter(letter);
		}

		public override void ExposeData()
		{
			base.ExposeData();
			Scribe_Collections.Look(ref cases, "cases", LookMode.Deep);
			Scribe_Collections.Look(ref memories, "memories", LookMode.Deep);
			Scribe_Collections.Look(ref workers, "workers", LookMode.Deep);
			Scribe_Collections.Look(ref threats, "threats", LookMode.Deep);
			Scribe_Collections.Look(ref pendingSwaps, "pendingSwaps", LookMode.Value);
			Scribe_Collections.Look(ref pendingRestores, "pendingRestores", LookMode.Value);
			Scribe_Collections.Look(ref gateWaits, "gateWaits", LookMode.Value);
			if (Scribe.mode == LoadSaveMode.Saving) PruneExits();
			Scribe_Collections.Look(ref exits, "exits", LookMode.Deep);
			Scribe_Values.Look(ref nextId, "nextId", 1);
			Scribe_Values.Look(ref totalCollected, "totalCollected");
			Scribe_Values.Look(ref lastRecruitOfferTick, "lastRecruitOfferTick", -999999);
			Scribe_Values.Look(ref barrierNoticeDone, "barrierNoticeDone");
			Scribe_Deep.Look(ref wanted, "wanted");
			Scribe_Deep.Look(ref levy, "levy");
			Scribe_Values.Look(ref levyBase, "levyBase", -1);
			if (Scribe.mode == LoadSaveMode.PostLoadInit)
			{
				if (levyBase < 0) levyBase = totalCollected;
				if (wanted != null && (wanted.pawn == null || wanted.issuer == null || wanted.map == null)) wanted = null;
				if (levy != null && (levy.faction == null || levy.map == null)) levy = null;
				if (cases == null) cases = new List<TollCase>();
				if (memories == null) memories = new List<FactionTollMemory>();
				if (workers == null) workers = new List<TollWorker>();
				if (threats == null) threats = new List<TollThreat>();
				threats.RemoveAll(t => t == null || t.map == null);
				memories.RemoveAll(m => m == null || m.faction == null);
				workers.RemoveAll(w => w == null || w.pawn == null);
				if (pendingSwaps == null) pendingSwaps = new List<int>();
				if (pendingRestores == null) pendingRestores = new List<int>();
				if (gateWaits == null) gateWaits = new List<int>();
				if (exits == null) exits = new List<TollExit>();
				exits.RemoveAll(e => e == null || e.pawn == null || e.booth == null);
				cases.RemoveAll(c => c == null || c.map == null);
			}
		}
	}
}
