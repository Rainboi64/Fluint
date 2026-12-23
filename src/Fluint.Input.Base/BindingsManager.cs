//
// BindingsManager.cs
//
// Copyright (C) 2021 Yaman Alhalabi
//

using System.Collections.Generic;
using System.Linq;
using Fluint.Layer.Configuration;
using Fluint.Layer.DependencyInjection;
using Fluint.Layer.Input;

namespace Fluint.Input.Base;

public class BindingsManager : IBindingsManager
{
    public static readonly IEnumerable<Binding> Default = new[]
    {
        new Binding { Tag = "GRID_SIZE_INCREASE", MainCombination = [Key.KeyPadAdd, Key.LeftControl] },
        new Binding { Tag = "SAVE_CONFIG", MainCombination = [Key.S, Key.LeftControl] },
        new Binding { Tag = "MOVE_CAMERA", MainCombination = [Key.Space] }
    };

    private readonly Dictionary<string, List<Binding>> _bindingsDictionary;
    private readonly IConfigurationManager _configurationManager;

    private string _current = "default";

    public BindingsManager(ModulePacket packet)
    {
        _configurationManager = packet.GetSingleton<IConfigurationManager>();

        if (_configurationManager.Contains<InputBindingsConfiguration>())
        {
            _bindingsDictionary = _configurationManager.Get<InputBindingsConfiguration>().Bindings;
        }
        else
        {
            _bindingsDictionary = new Dictionary<string, List<Binding>>
            {
                { "default", Default.ToList() }
            };
        }
    }

    public IInputManager InputManager
    {
        get;
        set;
    }

    public bool IsHeld(string bindName)
    {
        return IsHeld(GetBinding(bindName));
    }

    public bool IsHeld(Binding binding)
    {
        return binding is not null &&
               (Chord.IsHeld(InputManager, binding.MainCombination) ||
                Chord.IsHeld(InputManager, binding.SecondaryCombination));
    }

    public bool IsJustPressed(string bindName)
    {
        return IsJustPressed(GetBinding(bindName));
    }

    public bool IsJustPressed(Binding binding)
    {
        return binding is not null &&
               (Chord.IsJustPressed(InputManager, binding.MainCombination) ||
                Chord.IsJustPressed(InputManager, binding.SecondaryCombination));
    }

    public Binding GetBinding(string bindName)
    {
        // Damn it linq.
        // am going all out, not even a foreach.
        var bindings = _bindingsDictionary[_current];
        var count = bindings.Count;
        for (var i = 0; i < count; i++)
        {
            // looping through all of the bindings and checking if any key is pressed.
            var current = bindings[i];
            if (current.Tag == bindName)
            {
                return current;
            }
        }

        // not gonna except
        return null;
    }

    public IEnumerable<Binding> GetBindings()
    {
        return _bindingsDictionary[_current];
    }

    public void LoadCollection(string collectionTag)
    {
        _current = collectionTag;
    }

    public IEnumerable<Binding> GetCollection(string tag)
    {
        return _configurationManager.Get<InputBindingsConfiguration>().Bindings[tag];
    }

    public void SaveCurrentCollection(string tag)
    {
        if (_bindingsDictionary.ContainsKey(tag))
        {
            _bindingsDictionary[tag] = _bindingsDictionary[_current];
        }
        else
        {
            _bindingsDictionary.Add(tag, _bindingsDictionary[_current]);
        }

        _configurationManager.Add(new InputBindingsConfiguration(_bindingsDictionary));
    }

    public void LoadBinding(Binding binding)
    {
        _bindingsDictionary[_current].Add(binding);
    }

    public void LoadBindings(IEnumerable<Binding> bindings)
    {
        _bindingsDictionary[_current].AddRange(bindings);
    }
}