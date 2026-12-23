// 
// SureExitModal.cs
// 
// Copyright (C) 2022 Yaman Alhalabi

using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Functionality;
using Fluint.Layer.Functionality.Common;
using Fluint.Layer.Localization;
using Fluint.Layer.UI;

namespace Fluint.Editor.Layout.Controls.Modals;

public class SureExitModal : Control
{
    public SureExitModal(ModulePacket packet, ILocalizationManager localizationManager, IActionManager actionManager)
    {
        var messageBox = packet.CreateScoped<IMessageBox>();

        messageBox.Open = true;

        messageBox.Buttons = MessageBoxButton.OkCancel;
        messageBox.Title = localizationManager.Fetch("exit_confirmation_title", "Exit Fluint?");
        messageBox.Prompt = localizationManager.Fetch("exit_confirmation_message", "Do you really want to exit?");

        messageBox.OnClick =
        [
            () =>
            {
                if (messageBox.Result == MessageBoxResult.Ok)
                {
                    actionManager.GetAction<IGracefulExit>().Exit();
                }
            }
        ];

        Children.Add(messageBox);
    }
}