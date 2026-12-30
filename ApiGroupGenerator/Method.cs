using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}

namespace Excubo.Generators.Grouping
{
    internal readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IEnumerable<T>
        where T : IEquatable<T>
    {
        public static readonly EquatableArray<T> Empty = new EquatableArray<T>(ImmutableArray<T>.Empty);

        private readonly ImmutableArray<T> _array;

        public EquatableArray(ImmutableArray<T> array)
        {
            _array = array;
        }

        public bool IsEmpty => _array.IsDefaultOrEmpty;

        public int Length => _array.IsDefault ? 0 : _array.Length;

        public T this[int index] => AsImmutableArray()[index];

        public ImmutableArray<T> AsImmutableArray() => _array.IsDefault ? ImmutableArray<T>.Empty : _array;

        public bool Equals(EquatableArray<T> other)
        {
            var self = AsImmutableArray();
            var otherArray = other.AsImmutableArray();
            if (self.Length != otherArray.Length)
            {
                return false;
            }

            for (var i = 0; i < self.Length; i++)
            {
                if (!EqualityComparer<T>.Default.Equals(self[i], otherArray[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

        public override int GetHashCode()
        {
            var self = AsImmutableArray();
            unchecked
            {
                var hash = 17;
                for (var i = 0; i < self.Length; i++)
                {
                    var item = self[i];
                    hash = (hash * 31) + EqualityComparer<T>.Default.GetHashCode(item);
                }

                return hash;
            }
        }

        public ImmutableArray<T>.Enumerator GetEnumerator() => AsImmutableArray().GetEnumerator();

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => ((IEnumerable<T>)AsImmutableArray()).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable)AsImmutableArray()).GetEnumerator();

        public static bool operator ==(EquatableArray<T> left, EquatableArray<T> right) => left.Equals(right);

        public static bool operator !=(EquatableArray<T> left, EquatableArray<T> right) => !left.Equals(right);
    }

    internal static class EquatableArrayExtensions
    {
        public static EquatableArray<T> ToEquatableArray<T>(this IEnumerable<T> items)
            where T : IEquatable<T>
        {
            return new EquatableArray<T>(items.ToImmutableArray());
        }
    }
}
