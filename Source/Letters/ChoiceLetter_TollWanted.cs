using System.Collections.Generic;
using Verse;

namespace RimToll.Letters
{
	public class ChoiceLetter_TollWanted : ChoiceLetter
	{
		public override IEnumerable<DiaOption> Choices
		{
			get
			{
				if (GameComponent_TollState.Instance?.Wanted != null)
				{
					yield return new DiaOption("RimToll.OptionShowNotice".Translate())
					{
						action = UI.Dialog_TollWanted.Open,
						resolveTree = true,
					};
					yield return Option_Postpone;
				}
				yield return Option_Close;
			}
		}
	}
}
