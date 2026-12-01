using UnityEngine;

public class MuzzleFlashSet : ScriptableObject
{
    [System.Serializable]
    public struct FlashVariant
    {
        public Texture2D sheet;
        public bool rounded;
        [Tooltip("Направления боковых выбросов: угол вокруг ствола и отклонение от оси, в градусах. Пусто — исходная композиция.")]
        public Vector2[] directions;
    }

    public FlashVariant[] variants;
}
