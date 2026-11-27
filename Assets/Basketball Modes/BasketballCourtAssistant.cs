using System.Collections.Generic;
using UnityEngine;

public sealed partial class BasketballModeCoach
{
    [SerializeField] private GameObject basketballAssistantPrefab;
    [SerializeField] private ParticleSystem celebrationSmokePrefab;
    [SerializeField] private Shader assistantColorMaskShader;
    [SerializeField] private Shader universalParticleShader;
    [SerializeField] private Collider courtFloorCollider;

    private readonly List<CourtBallAssistant> courtAssistants =
        new List<CourtBallAssistant>();
    private readonly List<Material> generatedSmokeMaterials = new List<Material>();
    private Vector3 assistantCourtCenter;
    private float assistantHalfLength;
    private float assistantHalfWidth;

    private void InitializeCourtAssistants()
    {
        if (basketballAssistantPrefab == null ||
            northRim == null || southRim == null) return;

        GameObject courtFloor = GameObject.Find("Court Floor");
        Collider playSurface = courtFloor != null ? courtFloor.GetComponent<Collider>() : null;
        if (playSurface == null) playSurface = courtFloorCollider;
        Vector3 rimCenter = (northRim.position + southRim.position) * 0.5f;
        Vector3 axis = (southRim.position - northRim.position).normalized;
        axis.y = 0f;
        axis.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, axis).normalized;
        Bounds court = playSurface != null
            ? playSurface.bounds
            : new Bounds(rimCenter, new Vector3(15f, 0.2f, 28f));
        Vector3 center = court.center;
        center.y = rimCenter.y;
        float halfLength = Mathf.Max(1f, Mathf.Abs(Vector3.Dot(court.extents, new Vector3(
            Mathf.Abs(axis.x), 0f, Mathf.Abs(axis.z)))));
        float halfWidth = Mathf.Max(1f, Mathf.Abs(Vector3.Dot(court.extents, new Vector3(
            Mathf.Abs(side.x), 0f, Mathf.Abs(side.z)))));

        for (int i = 0; i < 2; i++)
        {
            Vector3 direction = i == 0 ? -axis : axis;
            Transform rim = i == 0 ? northRim : southRim;
            Vector3 position = center + direction * (halfLength + 0.75f) +
                side * (i == 0 ? -2.4f : 2.4f);
            position.y = courtFloorY;
            GameObject assistant = Instantiate(basketballAssistantPrefab, position,
                Quaternion.LookRotation(center - position));
            assistant.name = i == 0 ? "Blue half court ball assistant" :
                "Red half court ball assistant";
            courtAssistants.Add(assistant.AddComponent<CourtBallAssistant>());
            courtAssistants[i].Initialize(i == 0 ? new Color(0.08f, 0.36f, 0.92f) :
                new Color(0.86f, 0.08f, 0.06f), courtFloorY, assistantColorMaskShader,
                position, direction, side, center, halfLength, halfWidth);
        }

        assistantCourtCenter = center;
        assistantHalfLength = halfLength;
        assistantHalfWidth = halfWidth;
    }

    private void UpdateCourtAssistants()
    {
        Transform player = Camera.main != null ? Camera.main.transform : movementOrigin;
        foreach (CourtBallAssistant assistant in courtAssistants)
            if (assistant != null)
                assistant.Tick(player, assistantCourtCenter, assistantHalfLength, assistantHalfWidth);
    }

    private void CleanupCourtAssistants()
    {
        foreach (CourtBallAssistant assistant in courtAssistants)
            if (assistant != null) Destroy(assistant.gameObject);
        courtAssistants.Clear();
        CourtBallAssistant.ReleaseClaims();
        foreach (Material material in generatedSmokeMaterials)
            if (material != null) Destroy(material);
        generatedSmokeMaterials.Clear();
    }

    private void ConfigureCelebrationSmoke(ParticleSystem smoke)
    {
        ParticleSystemRenderer renderer = smoke.GetComponent<ParticleSystemRenderer>();
        Shader shader = universalParticleShader;
        if (renderer == null || renderer.sharedMaterial == null || shader == null) return;

        Material source = renderer.sharedMaterial;
        Material compatible = new Material(source);
        Texture texture = source.HasProperty("_MainTex") ? source.GetTexture("_MainTex") : null;
        Color color = source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white;
        compatible.shader = shader;
        if (texture != null && compatible.HasProperty("_BaseMap"))
            compatible.SetTexture("_BaseMap", texture);
        if (compatible.HasProperty("_BaseColor")) compatible.SetColor("_BaseColor", color);
        if (compatible.HasProperty("_Surface")) compatible.SetFloat("_Surface", 1f);
        if (compatible.HasProperty("_Blend")) compatible.SetFloat("_Blend", 0f);
        compatible.renderQueue = 3000;
        renderer.sharedMaterial = compatible;
        generatedSmokeMaterials.Add(compatible);
    }
}
