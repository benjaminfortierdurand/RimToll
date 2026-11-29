using System.Collections.Generic;
using Verse;

namespace RimToll.Letters
{
	public class ChoiceLetter_TollLevy : ChoiceLetter
	{
		public override bool CanDismissWithRightClick => false;

		public override IEnumerable<DiaOption> Choices
		{
			get
			{
				GameComponent_TollState comp = GameComponent_TollState.Instance;
				TollLevy levy = comp?.Levy;
				if (levy == null)
				{
					yield return Option_Close;
					yield break;
				}
				int stored = comp.SilverInStorage(levy.map);
				var full = new DiaOption("RimToll.LevyPayFull".Translate(levy.amount))
				{
					action = () => comp.AnswerLevy(TollLevy.PayFull),
					resolveTree = true,
				};
				if (stored < levy.amount) full.Disable("RimToll.LevyNoSilver".Translate(stored));
				yield return full;
				var half = new DiaOption("RimToll.LevyPayHalf".Translate(levy.Half))
				{
					action = () => comp.AnswerLevy(TollLevy.PayHalf),
					resolveTree = true,
				};
				if (stored < levy.Half) half.Disable("RimToll.LevyNoSilver".Translate(stored));
				yield return half;
				yield return new DiaOption("RimToll.LevyRefuse".Translate())
				{
					action = () => comp.AnswerLevy(TollLevy.Refuse),
					resolveTree = true,
				};
				yield return Option_Postpone;
			}
		}
	}
}
