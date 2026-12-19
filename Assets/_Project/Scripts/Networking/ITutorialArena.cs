using System;
using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Networking
{
    public interface ITutorialEntry
    {
        ITutorialArena BeginTraining();
    }

    public interface ITutorialArena
    {
        Transform Player { get; }
        Vector3 Spawn { get; }
        Vector3 Target { get; }
        Vector3 PickupPoint { get; }
        WeaponKind Equipped { get; }
        event Action<AttackExecutedEvent> Hit;
        void Prepare(int island);
        void SetActive(bool active);
        void Recover(WeaponKind required);
        void Clear();
    }
}
