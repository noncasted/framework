using UnityEngine;

namespace Internal;

public static class RandomExtensions
{
    public static Vector2 RandomDirection()
    {
        var angle = Random.Range(0f, Mathf.PI * 2f);
        return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
    }

    public static float RandomNormalized()
    {
        return Random.Range(-1f, 1f);
    }

    public static float RandomOne()
    {
        return Random.Range(0f, 1f);
    }

    public static int RandomPercent()
    {
        return Random.Range(0, 100);
    }

    public static Vector2 RandomPosition(int from, int to)
    {
        return new Vector2(Random.Range(from, to), Random.Range(from, to));
    }
}