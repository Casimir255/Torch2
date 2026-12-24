using System;
using System.Collections.Generic;
using System.Text;
using Torch2.API.Models.Commands;

namespace Torch2.Utils.Services.Commands.Contexts
{
    public class CommandContextAccessor
    {
        public ICommandContext context { get; set; }
    }
}
