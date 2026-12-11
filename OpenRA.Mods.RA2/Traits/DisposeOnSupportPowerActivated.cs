#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Removes this actor from the world once one of its support powers has been used. " +
		"Use it on single-use support power proxy actors (together with OneShot and AllowMultiple on the power).")]
	public class DisposeOnSupportPowerActivatedInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) { return new DisposeOnSupportPowerActivated(); }
	}

	public class DisposeOnSupportPowerActivated : INotifySupportPower
	{
		void INotifySupportPower.Charged(Actor self) { }

		void INotifySupportPower.Activated(Actor self)
		{
			// At the end of the frame, so the power can finish using the actor first.
			self.World.AddFrameEndTask(w =>
			{
				if (!self.Disposed)
					self.Dispose();
			});
		}
	}
}
