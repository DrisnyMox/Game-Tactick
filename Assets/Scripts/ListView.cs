using System.Collections;
using System.Collections.Generic;

/// <summary>
/// Список только для чтения, который foreach обходит без памяти: IReadOnlyList выделяет перечислитель на каждый обход,
/// а персонажей, добычу и точки эвакуации игра обходит каждый кадр (CharacterHealth.All, Pickup.All, ExtractionZone.All)
/// </summary>
public readonly struct ListView<T> : IReadOnlyList<T>
{
    readonly List<T> list;

    public ListView(List<T> list) => this.list = list;

    public int Count => list.Count;
    public T this[int index] => list[index];
    public List<T>.Enumerator GetEnumerator() => list.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => list.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => list.GetEnumerator();
}
