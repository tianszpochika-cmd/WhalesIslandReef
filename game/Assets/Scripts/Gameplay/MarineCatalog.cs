using UnityEngine;
using Whalebone.Systems.Ecology;

namespace Whalebone.Gameplay
{
    /// <summary>由 ImportMarine 绑定的海洋动物模型，不持有运行时位置或行为状态。</summary>
    public sealed class MarineCatalog : ScriptableObject
    {
        [SerializeField] private GameObject bottlenose = null;
        [SerializeField] private GameObject reefShark = null;
        [SerializeField] private GameObject humpback = null;

        [SerializeField] private Material submerged = null;
        internal Material Submerged => submerged;

        public GameObject Get(AnimalKind kind) => kind switch
        {
            AnimalKind.Bottlenose => bottlenose,
            AnimalKind.ReefShark => reefShark,
            AnimalKind.Humpback => humpback,
            _ => null
        };
    }
}
