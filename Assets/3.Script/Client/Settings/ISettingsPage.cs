using System;
using UnityEngine;

namespace N3.Client.Settings
{
    public enum SettingsPage { Screen, Sound }
    public interface ISettingsPage 
    { 
        SettingsPage Page { get; } 
    }
}
