using System;

namespace ExternalAPIs
{
    public class TopStreamQuery : PagedQuery, IEquatable<TopStreamQuery>
    {
        public TopStreamQuery()
        {
            Take = 10;
        }

        public string GameName { get; set; }

        /// <summary>Language code of the streams to list, or null for every language.</summary>
        public string Language { get; set; }

        public bool Equals(TopStreamQuery other)
        {
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;
            return base.Equals(other) && GameName == other.GameName && Language == other.Language;
        }

        public override bool Equals(object obj)
        {
            if (ReferenceEquals(null, obj)) return false;
            if (ReferenceEquals(this, obj)) return true;
            if (obj.GetType() != this.GetType()) return false;
            return Equals((TopStreamQuery) obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hashCode = (base.GetHashCode() * 397) ^ (GameName != null ? GameName.GetHashCode() : 0);
                return (hashCode * 397) ^ (Language != null ? Language.GetHashCode() : 0);
            }
        }
    }
}