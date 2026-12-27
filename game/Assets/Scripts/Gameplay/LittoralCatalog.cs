using UnityEngine;
using Whalebone.Systems.Ecology;

namespace Whalebone.Gameplay
{
    /// <summary>浅水和岸边动物外观，由 ImportLittoral 绑定。无动物行为状态。</summary>
    public sealed class LittoralCatalog : ScriptableObject
    {
        [SerializeField] private GameObject greenTurtle = null;
        [SerializeField] private GameObject manta = null;
        [SerializeField] private GameObject macaw = null;
        [SerializeField] private GameObject iguana = null;
        [SerializeField] private GameObject hermitCrab = null;

        public GameObject Get(AnimalKind kind) => kind switch
        {
            AnimalKind.GreenTurtle => greenTurtle,
            AnimalKind.Manta => manta,
            AnimalKind.Macaw => macaw,
            AnimalKind.Iguana => iguana,
            AnimalKind.HermitCrab => hermitCrab,
            _ => null
        };
    }
}
