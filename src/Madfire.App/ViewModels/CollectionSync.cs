using System.Collections.ObjectModel;

namespace Madfire.App.ViewModels;

public static class CollectionSync
{
    /// <summary>
    /// Aplica a lista nova reaproveitando os itens que já existem. Recriar tudo tiraria o foco
    /// do campo que o usuário está editando a cada mudança feita por outra pessoa.
    /// </summary>
    public static void Sync<TItem, TModel>(
        this ObservableCollection<TItem> target, IReadOnlyList<TModel> models,
        Func<TItem, string> itemKey, Func<TModel, string> modelKey,
        Func<TModel, TItem> create, Action<TItem, TModel> update)
    {
        var keys = models.Select(modelKey).ToHashSet();
        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!keys.Contains(itemKey(target[i])))
                target.RemoveAt(i);
        }

        for (var i = 0; i < models.Count; i++)
        {
            var model = models[i];
            var key = modelKey(model);
            var index = i;
            while (index < target.Count && itemKey(target[index]) != key)
                index++;

            if (index == target.Count)
                target.Insert(i, create(model));
            else if (index != i)
                target.Move(index, i);
            update(target[i], model);
        }
    }
}
