using System;
using UnityEngine;

namespace Internal;

public static class DirectionUtils
{
    // A direction from an arbitrary vector: a zero one points right.
    public static Vector2 NormalizeRight(Vector2 value)
    {
        return value.sqrMagnitude > 0.0001f ? value.normalized : Vector2.right;
    }

    public static Quaternion RotationTo(this Transform from, Transform to)
    {
        var direction = (Vector2)(to.position - from.position).normalized;
        return Quaternion.Euler(0f, 0f, direction.ToAngle());
    }

    extension(Vector2 direction)
    {
        public float ToAngle()
        {
            var angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;

            if (angle < 0)
                angle += 360f;

            return angle;
        }

        public Horizontal ToHorizontal()
        {
            if (Mathf.Approximately(direction.x, 0f) == true)
                return Horizontal.Right;

            if (direction.x > 0f)
                return Horizontal.Right;

            return Horizontal.Left;
        }

        public Quaternion ToRotation()
        {
            var angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;

            if (angle < 0)
                angle += 360f;

            return Quaternion.Euler(0f, 0f, angle);
        }

        public bool IsVertical()
        {
            if (Mathf.Approximately(direction.x, 0f) == false)
                return false;

            if (Mathf.Approximately(direction.y, 0f) == true)
                return false;

            return true;
        }

        public bool IsZero()
        {
            if (Mathf.Approximately(direction.x, 0f) == false)
                return false;

            if (Mathf.Approximately(direction.y, 0f) == false)
                return false;

            return true;
        }

        public bool IsAlong(Vector2 b)
        {
            if (direction.x > 0 && b.x > 0)
                return true;

            if (direction.x < 0 && b.x < 0)
                return true;

            if (direction.y > 0 && b.y > 0)
                return true;

            if (direction.y < 0 && b.y < 0)
                return true;

            return false;
        }

        public Vector2 RotateClamped(Vector2 target, float clampAngle)
        {
            var sourceAngle = direction.ToAngle();
            var targetAngle = target.ToAngle();

            // The signed shortest arc: 350 -> 10 is +20, not -340.
            var delta = Mathf.DeltaAngle(sourceAngle, targetAngle);
            delta = Mathf.Clamp(delta, -clampAngle, clampAngle);

            return (sourceAngle + delta).ToAngle().ToVector2();
        }
    }

    public static Horizontal ToHorizontal(this float x)
    {
        if (x < 0)
            return Horizontal.Left;

        return Horizontal.Right;
    }

    public static Vector2Int Normalized(this Vector2Int direction)
    {
        return new Vector2Int(Math.Clamp(direction.x, -1, 1), Math.Clamp(direction.y, -1, 1));
    }

    public static Vector2 Random(float minDistance, float maxDistance)
    {
        var distance = UnityEngine.Random.Range(minDistance, maxDistance);
        var randomX = UnityEngine.Random.Range(-1f, 1f);
        var randomY = UnityEngine.Random.Range(-1f, 1f);
        var direction = new Vector2(randomX, randomY).normalized;
        return direction * distance;
    }
}