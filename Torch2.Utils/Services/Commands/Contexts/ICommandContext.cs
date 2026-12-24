using Torch2.Utils.Services.Commands;
using System;
using System.Collections.Generic;
using System.Text;
using Torch2.API.Models.Commands;

namespace Torch2.API.Models.Commands
{
    public interface ICommandContext
    {
        CommandTypeEnum CommandTypeContext { get; }   

        /// <summary>Who runs it: a user of the website, or the console.</summary>
        string Caller { get; }

        string CommandName { get; }

        CommandDescriptor Command { get; }




        void Respond(string response);

        void RespondLine(string response);

        /// <summary>Says why the command didn't work.</summary>
        void Fail(string reason);

    }
}
