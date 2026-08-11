using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FireSim.Core.Enums;

public enum FireState
{
    Unburned,
    Heating,
    Burning,
    Burned,
    Cooling
    //TODO: Implement cooling state and transition logic.
    //Probably the best is to save a total heat change for the cells and then assign it, or save a delta heat change for each cell and apply it at the end of the tick. We could also display it. 
}
