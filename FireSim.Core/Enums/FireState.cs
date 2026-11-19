using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FireSim.Core.Enums;

public enum FireState
{
    /// <summary>No heat, not affected by fire.</summary>
    Unburned,
    /// <summary>Received heat this tick but has not reached its ignition threshold.</summary>
    Heating,
    /// <summary>On fire: radiates heat to neighbours and consumes fuel.</summary>
    Burning,
    /// <summary>Fuel exhausted. Absorbs no heat; its residual heat decays.</summary>
    Burned,
    /// <summary>Unburnt cell that still holds heat but received none this tick. Returns to Unburned at 0 heat.</summary>
    Cooling
}
