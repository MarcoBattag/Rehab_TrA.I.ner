using UnityEngine;
using UnityEngine.UI;

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Lightweight two-color linear gradient effect for UGUI Graphics (Images, Pill Buttons, Cards).
    /// Works in both Edit Mode and Play Mode without requiring custom shaders.
    /// </summary>
    [AddComponentMenu("Rehab TrA.I.ner/UI Gradient")]
    [RequireComponent(typeof(Graphic))]
    [ExecuteAlways]
    public class UIGradient : BaseMeshEffect
    {
        public enum Direction
        {
            Horizontal,
            Vertical,
            Diagonal
        }

        [SerializeField] private Color startColor = new Color(0.46f, 0.90f, 0.62f, 1f);
        [SerializeField] private Color endColor = new Color(0.13f, 0.76f, 0.64f, 1f);
        [SerializeField] private Direction direction = Direction.Horizontal;

        public Color StartColor
        {
            get => startColor;
            set { startColor = value; SetDirty(); }
        }

        public Color EndColor
        {
            get => endColor;
            set { endColor = value; SetDirty(); }
        }

        public Direction GradientDirection
        {
            get => direction;
            set { direction = value; SetDirty(); }
        }

        public void SetColors(Color start, Color end, Direction dir = Direction.Horizontal)
        {
            startColor = start;
            endColor = end;
            direction = dir;
            SetDirty();
        }

        private void SetDirty()
        {
            if (graphic != null)
                graphic.SetVerticesDirty();
        }

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || vh.currentVertCount == 0)
                return;

            UIVertex vertex = default;
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;

            for (int i = 0; i < vh.currentVertCount; i++)
            {
                vh.PopulateUIVertex(ref vertex, i);
                if (vertex.position.x < minX) minX = vertex.position.x;
                if (vertex.position.x > maxX) maxX = vertex.position.x;
                if (vertex.position.y < minY) minY = vertex.position.y;
                if (vertex.position.y > maxY) maxY = vertex.position.y;
            }

            float width = Mathf.Max(0.0001f, maxX - minX);
            float height = Mathf.Max(0.0001f, maxY - minY);

            for (int i = 0; i < vh.currentVertCount; i++)
            {
                vh.PopulateUIVertex(ref vertex, i);
                float nx = (vertex.position.x - minX) / width;
                float ny = (vertex.position.y - minY) / height;

                float t;
                switch (direction)
                {
                    case Direction.Vertical:
                        t = 1f - ny;
                        break;
                    case Direction.Diagonal:
                        t = (nx + (1f - ny)) * 0.5f;
                        break;
                    default:
                        t = nx;
                        break;
                }

                Color gradColor = Color.Lerp(startColor, endColor, Mathf.Clamp01(t));
                Color baseColor = vertex.color;
                vertex.color = new Color(
                    baseColor.r * gradColor.r,
                    baseColor.g * gradColor.g,
                    baseColor.b * gradColor.b,
                    baseColor.a * gradColor.a);

                vh.SetUIVertex(vertex, i);
            }
        }
    }
}
