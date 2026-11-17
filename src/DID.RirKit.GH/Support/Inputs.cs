using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Types;

namespace DID.RirKit.GH.Support;

/// <summary>
/// Reads component inputs by name. A ZUI component may hide (remove) any non-binding input, so an
/// input that is not on the component is treated exactly like an input without data.
/// </summary>
static class Inputs
{
    /// <summary>False when the input named <paramref name="name"/> is not on the component or has no data. Never throws.</summary>
    public static bool TryGet<T>(IGH_Component c, IGH_DataAccess DA, string name, [MaybeNullWhen(false)] out T value)
    {
        value = default;
        try
        {
            var index = c.Params.IndexOfInputParam(name);
            if (index < 0) return false;

            T data = default!;
            if (!DA.GetData(index, ref data) || data is null) return false;

            value = data;
            return true;
        }
        catch (Exception)
        {
            value = default;
            return false;
        }
    }

    /// <summary>False when the input named <paramref name="name"/> is not on the component or has no data. Never throws.</summary>
    public static bool TryGetList<T>(IGH_Component c, IGH_DataAccess DA, string name, out List<T> values)
    {
        values = new List<T>();
        try
        {
            var index = c.Params.IndexOfInputParam(name);
            if (index < 0) return false;

            var data = new List<T>();
            if (!DA.GetDataList(index, data) || data.Count == 0) return false;

            values = data;
            return true;
        }
        catch (Exception)
        {
            values = new List<T>();
            return false;
        }
    }

    /// <summary>
    /// Every item of the tree input named <paramref name="name"/>, all branches flattened in stored path order
    /// (nulls kept; items that are not <typeparamref name="T"/> become null). False when the input is not on the component or has no data. Never throws.
    /// </summary>
    public static bool TryGetFlatTree<T>(IGH_Component c, IGH_DataAccess DA, string name, out List<T> values) where T : class, IGH_Goo
    {
        values = new List<T>();
        try
        {
            var index = c.Params.IndexOfInputParam(name);
            if (index < 0) return false;

            // Not DA.GetDataTree: it needs the param's exact goo type and shows a breakpoint dialog on mismatch.
            var tree = c.Params.Input[index].VolatileData;
            if (tree is null) return false;

            var data = new List<T>(tree.DataCount);
            foreach (var path in tree.Paths)
            {
                var branch = tree.get_Branch(path);
                if (branch is null) continue;
                foreach (var item in branch)
                    data.Add((item as T)!);   // null or non-T items become null
            }
            if (data.Count == 0) return false;

            values = data;
            return true;
        }
        catch (Exception)
        {
            values = new List<T>();
            return false;
        }
    }

    /// <summary>True when the input named <paramref name="name"/> is a number parameter set to degrees.</summary>
    public static bool UsesDegrees(IGH_Component c, string name)
    {
        var index = c.Params.IndexOfInputParam(name);
        return index >= 0 && c.Params.Input[index] is Param_Number number && number.UseDegrees;
    }
}
