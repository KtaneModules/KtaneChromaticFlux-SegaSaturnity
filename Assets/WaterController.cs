using UnityEngine;
using System.Collections.Generic;
using System;

public class WaterController : MonoBehaviour
{
    public Transform tube;
    public MeshFilter waterMeshFilter;
    public MeshRenderer waterRenderer;

    public Material liquidMaterial;
    public Material surfaceMaterial;

    [Range(0f, 1f)]
    public float fillAmount = 0.5f;

    [Range(0f, 1f)]
    public float surfaceLightness = 0.6f;

    [Range(8, 32)]
    public int heightSamples = 16;
    [Range(8, 32)]
    public int radialSamples = 8;
    [Range(16, 64)]
    public int angularSamples = 24;

    public float sloshStrength = 45f;
    public float sloshDamping = 1.5f;

    [Range(0f, 45f)]
    public float maxSloshAngle = 20f;

    public float linearSloshStrength = 0.25f;
    public float maxLinearAcceleration = 25f;

    public float angularSloshStrength = 0.08f;
    public float angularSloshDamping = 1f;
    public float maxAngularSlosh = 20f;

    // Catmull-Rom spline interpolation (1 = raw rim, 2 = smooth).
    [Range(1, 6)]
    public int perimeterSubdivisions = 3;

    [Range(0f, 1f)]
    public float rimNormalSmoothing = 0.35f;

    public float surfaceRadialOverlap = 0f;
    public float surfaceVerticalOverlap = 0.0001f;

    public float surfaceUVScale = 1f;
    public float rippleResponseMultiplier = 1f;

    public float colorTransitionSpeed = 0.2f;
    public float colorMovementMultiplier = 1.5f;
    public float movementMixingThreshold = 7f;

    private Color currentWaterColor;
    private Color targetWaterColor;

    private Material runtimeLiquidMaterial;
    private Material runtimeSurfaceMaterial;

    private Mesh originalMesh;
    private Mesh generatedMesh;

    // Reusable buffers
    private float[] heights;
    private readonly List<Vector3> intersectionPoints = new List<Vector3>(128);
    private readonly List<Vector3> uniquePoints = new List<Vector3>(64);
    private readonly List<Vector3> smoothPerimeter = new List<Vector3>(256);
    private readonly List<int> surfaceTriangles = new List<int>(768);

    private Vector3[] cachedOriginalVertices;
    private int[] cachedOriginalTriangles;
    private Vector3[] cachedOriginalNormals;
    private Vector2[] cachedOriginalUV;

    private Vector3[] generatedVertices;
    private Vector3[] generatedNormals;
    private Vector2[] generatedUV;
    private int[] surfaceTrianglesArray;

    private Vector3 lastPosition;
    private Quaternion lastRotation;
    private Vector3 lastScale;
    private float lastFill = -1f;
    private float lastSurfaceLightness = -1f;

    private Vector3 waterNormal;
    private Vector3 waterNormalVelocity;
    private Vector3 previousWaterNormal;

    private Vector3 previousTubePosition;
    private Vector3 previousLinearVelocity;
    private bool hasPreviousLinearVelocity;

    private Quaternion previousTubeRotation;

    private Vector3 angularVelocity;
    private Vector3 secondarySlosh;
    private Vector3 secondarySloshVelocity;

    private float surfaceWavePhase;

    void Start() {
        if (tube == null) tube = transform;

        originalMesh = waterMeshFilter.sharedMesh;

        cachedOriginalVertices = originalMesh.vertices;
        cachedOriginalTriangles = originalMesh.triangles;
        cachedOriginalNormals = originalMesh.normals;
        cachedOriginalUV = originalMesh.uv;

        generatedMesh = new Mesh();
        generatedMesh.name = "Generated Water Mesh";
        generatedMesh.MarkDynamic();

        waterRenderer.materials = new Material[] { liquidMaterial, surfaceMaterial };

        runtimeLiquidMaterial = waterRenderer.materials[0];
        runtimeSurfaceMaterial = waterRenderer.materials[1];

		Color[] startColors = { Color.red, Color.green, Color.blue };
        currentWaterColor = startColors[UnityEngine.Random.Range(0 , 3)];
        targetWaterColor = currentWaterColor;
		
		fillAmount = UnityEngine.Random.Range(0.25f , 0.75f);

        ApplyWaterColorsToMaterials();
        ResetSimulationState();
        CalculateWater();
    }

    void LateUpdate() {
        SimulateWater(Time.deltaTime);

        if (!Mathf.Approximately(surfaceLightness, lastSurfaceLightness))
			ApplyWaterColorsToMaterials();

        bool transformChanged = tube.position != lastPosition || tube.rotation != lastRotation ||
                                tube.lossyScale != lastScale || !Mathf.Approximately(fillAmount, lastFill);

        bool waterChanged = Vector3.Angle(waterNormal, previousWaterNormal) > 0.001f;

        if (transformChanged || waterChanged) CalculateWater();

        previousWaterNormal = waterNormal;
    }

    public void MixWater(Color waterColor, float amount) {
        if (!IsFiniteColor(waterColor)) return;

        amount = Mathf.Clamp01(amount);
        targetWaterColor = Color.Lerp(targetWaterColor, waterColor, amount);
    }

    private Color GetSurfaceColor(Color waterColor) {
        Color lighter = Color.Lerp(waterColor, Color.white, Mathf.Clamp01(surfaceLightness));
        lighter.a = waterColor.a;
        return lighter;
    }

    private void ApplyWaterColorsToMaterials() {
        lastSurfaceLightness = surfaceLightness;

        if (!IsFiniteColor(currentWaterColor)) currentWaterColor = targetWaterColor;

        if (runtimeLiquidMaterial != null && runtimeLiquidMaterial.HasProperty("_WaterColor")) {
            runtimeLiquidMaterial.SetColor("_WaterColor", currentWaterColor);
        }

        if (runtimeSurfaceMaterial != null && runtimeSurfaceMaterial.HasProperty("_SurfaceColor")) {
            runtimeSurfaceMaterial.SetColor("_SurfaceColor", GetSurfaceColor(currentWaterColor));
        }
    }

    void UpdateWaterColors(float movementAmount, float deltaTime) {
        if (movementAmount < movementMixingThreshold || deltaTime <= 0f)  return;

        float transition = 1f - Mathf.Exp(-movementAmount * colorTransitionSpeed * colorMovementMultiplier * deltaTime);
        transition = Mathf.Clamp01(transition);

        currentWaterColor = Color.Lerp(currentWaterColor, targetWaterColor, transition);
        ApplyWaterColorsToMaterials();
    }

    void UpdateSurfaceShaderParameters(float sloshEnergy, float deltaTime) {
        if (runtimeSurfaceMaterial == null) return;

        float scaledEnergy = sloshEnergy * rippleResponseMultiplier;
        surfaceWavePhase += deltaTime * (1f + scaledEnergy * 4f);

        runtimeSurfaceMaterial.SetFloat("_SloshIntensity", scaledEnergy);
		runtimeSurfaceMaterial.SetFloat("_WavePhase", surfaceWavePhase);
		runtimeSurfaceMaterial.SetFloat("_FillAmount", Mathf.Clamp01(fillAmount));
    }

    void SimulateWater(float rawDeltaTime) {
        if (rawDeltaTime <= 0f) return;

        float deltaTime = Mathf.Min(rawDeltaTime, 0.05f);

        Vector3 currentPosition = tube.position;
        Vector3 linearAcceleration = Vector3.zero;

        if (IsFiniteVector3(currentPosition) && IsFiniteVector3(previousTubePosition)) {
            Vector3 currentLinearVelocity = (currentPosition - previousTubePosition) / deltaTime;

            if (hasPreviousLinearVelocity && IsFiniteVector3(currentLinearVelocity)) {
                linearAcceleration = (currentLinearVelocity - previousLinearVelocity) / deltaTime;
                linearAcceleration = Vector3.ClampMagnitude(linearAcceleration, maxLinearAcceleration);
            }

            previousLinearVelocity = currentLinearVelocity;
            hasPreviousLinearVelocity = true;
        }
        else {
            ResetSimulationState();
            return;
        }

        previousTubePosition = currentPosition;

        Vector3 localLinearAcceleration = tube.InverseTransformDirection(linearAcceleration);
        if (!IsFiniteVector3(localLinearAcceleration)) {
            ResetSimulationState();
            return;
        }

        Quaternion deltaRotation = tube.rotation * Quaternion.Inverse(previousTubeRotation);

        float angle;
        Vector3 rotationAxis;

        deltaRotation.ToAngleAxis(out angle, out rotationAxis);

        if (angle > 180f) angle -= 360f;

        if (float.IsNaN(angle) || float.IsInfinity(angle) || !IsFiniteVector3(rotationAxis)) {
            ResetSimulationState();
            return;
        }

        if (rotationAxis.sqrMagnitude < 0.000001f || Mathf.Abs(angle) < 0.0001f) {
            angularVelocity = Vector3.zero;
        } else {
            angularVelocity = rotationAxis.normalized * angle * Mathf.Deg2Rad / deltaTime;
        }

        previousTubeRotation = tube.rotation;

        Vector3 localAngularVelocity = tube.InverseTransformDirection(angularVelocity);

        if (!IsFiniteVector3(localAngularVelocity)) {
            ResetSimulationState();
            return;
        }

        float movementAmount = localAngularVelocity.magnitude + localLinearAcceleration.magnitude * 0.25f;

        UpdateWaterColors(movementAmount, deltaTime);

        Vector3 angularTarget = new Vector3(localAngularVelocity.z, 0f, -localAngularVelocity.x) * angularSloshStrength * 1.5f;

        angularTarget = Vector3.ClampMagnitude(angularTarget, maxAngularSlosh * Mathf.Deg2Rad);

        Vector3 secondaryAcceleration = (angularTarget - secondarySlosh) * (sloshStrength * 1.5f);

        secondaryAcceleration -= secondarySloshVelocity * angularSloshDamping;
        secondarySloshVelocity += secondaryAcceleration * deltaTime;

        secondarySlosh += secondarySloshVelocity * deltaTime;

        Vector3 localUp = GetSafeLocalUp();

        Vector3 linearImpulse = new Vector3(-localLinearAcceleration.x, 0f, -localLinearAcceleration.z) * linearSloshStrength;

        Vector3 acceleration = (localUp - waterNormal) * sloshStrength;

        acceleration -= waterNormalVelocity * sloshDamping;

        acceleration += secondarySlosh + linearImpulse;

        waterNormalVelocity += acceleration * deltaTime;

        waterNormal += waterNormalVelocity * deltaTime;

        if (!IsFiniteVector3(waterNormal) || !IsFiniteVector3(waterNormalVelocity) || !IsFiniteVector3(secondarySlosh) || !IsFiniteVector3(secondarySloshVelocity) || waterNormal.sqrMagnitude < 0.000001f) {
            ResetSimulationState();
            return;
        }

        waterNormal.Normalize();

        float angleFromUp = Vector3.Angle(localUp, waterNormal);

        if (angleFromUp > maxSloshAngle) {
            waterNormal = Vector3.RotateTowards(localUp, waterNormal, maxSloshAngle * Mathf.Deg2Rad, 0f).normalized;
            waterNormalVelocity *= 0.5f;
        }

        float sloshEnergy = waterNormalVelocity.magnitude + secondarySloshVelocity.magnitude;
        UpdateSurfaceShaderParameters(sloshEnergy, deltaTime);
    }

    void CalculateWater() {
        lastPosition = tube.position;
        lastRotation = tube.rotation;
        lastScale = tube.lossyScale;
        lastFill = fillAmount;

        Vector3 worldNormal = tube.TransformDirection(waterNormal);

        if (!IsFiniteVector3(worldNormal) || worldNormal.sqrMagnitude < 0.000001f) {
            ResetSimulationState();
            worldNormal = tube.TransformDirection(waterNormal);
        }

        worldNormal.Normalize();

        Bounds bounds = originalMesh.bounds;

        int count = heightSamples * radialSamples * angularSamples;

        if (heights == null || heights.Length != count) heights = new float[count];

        int index = 0;
        Transform meshTransform = waterMeshFilter.transform;

        for (int y = 0; y < heightSamples; y++) {
            float localY = Mathf.Lerp(bounds.min.y, bounds.max.y, (y + 0.5f) / heightSamples);

            for (int r = 0; r < radialSamples; r++) {
                float radius = Mathf.Sqrt((r + 0.5f) / radialSamples);

                for (int a = 0; a < angularSamples; a++) {
                    float angle = a * Mathf.PI * 2f / angularSamples;

                    Vector3 localPoint = new Vector3(bounds.extents.x * radius * Mathf.Cos(angle), localY, bounds.extents.z * radius * Mathf.Sin(angle));
                    Vector3 worldPoint = meshTransform.TransformPoint(localPoint);

                    heights[index++] = Vector3.Dot(worldPoint, worldNormal);
                }
            }
        }

        Array.Sort(heights);

        float clampedFill = Mathf.Clamp01(fillAmount);
        float level;

        if (clampedFill <= 0f) {
            level = heights[0] - 0.001f;
        } else if (clampedFill >= 1f) {
            level = heights[heights.Length - 1] + 0.001f;
        } else {
            float samplePosition = clampedFill * (heights.Length - 1);

            int lower = Mathf.FloorToInt(samplePosition);
            int upper = Mathf.Min(lower + 1, heights.Length - 1);

            level = Mathf.Lerp(heights[lower], heights[upper], samplePosition - lower);
        }

        if (float.IsNaN(level) || float.IsInfinity(level)) level = 0f;

        runtimeLiquidMaterial.SetVector("_WaterPlane", new Vector4(worldNormal.x, worldNormal.y, worldNormal.z, level));

        GenerateSurface(level, worldNormal, clampedFill);
    }

    void GenerateSurface(float level, Vector3 normal, float clampedFill)
    {
        if (clampedFill <= 0f || clampedFill >= 1f) {
            generatedMesh.Clear();
            waterMeshFilter.sharedMesh = originalMesh;
            return;
        }

        if (cachedOriginalVertices == null || cachedOriginalVertices.Length == 0 || cachedOriginalTriangles == null || cachedOriginalTriangles.Length < 3) {
            waterMeshFilter.sharedMesh = originalMesh;
            return;
        }

        intersectionPoints.Clear();
        Transform meshTransform = waterMeshFilter.transform;

        for (int i = 0; i < cachedOriginalTriangles.Length; i += 3) {
            Vector3 a = meshTransform.TransformPoint(cachedOriginalVertices[cachedOriginalTriangles[i]]);
            Vector3 b = meshTransform.TransformPoint(cachedOriginalVertices[cachedOriginalTriangles[i + 1]]);
            Vector3 c = meshTransform.TransformPoint(cachedOriginalVertices[cachedOriginalTriangles[i + 2]]);

            AddIntersection(a, b, level, normal, intersectionPoints);
            AddIntersection(b, c, level, normal, intersectionPoints);
            AddIntersection(c, a, level, normal, intersectionPoints);
        }

        uniquePoints.Clear();

        for (int i = 0; i < intersectionPoints.Count; i++) {
            Vector3 point = intersectionPoints[i];
            if (!IsFiniteVector3(point))
                continue;

            bool exists = false;
            for (int j = 0; j < uniquePoints.Count; j++) {
                if ((uniquePoints[j] - point).sqrMagnitude < 1e-10f) {
                    exists = true;
                    break;
                }
            }

            if (!exists) uniquePoints.Add(point);
        }

        if (uniquePoints.Count < 3) {
            waterMeshFilter.sharedMesh = originalMesh;
            return;
        }

        Vector3 referenceAxis = Mathf.Abs(normal.y) < 0.99f ? Vector3.up : Vector3.right;

        Vector3 axisU = Vector3.Cross(normal, referenceAxis);
        if (axisU.sqrMagnitude < 0.000001f) axisU = Vector3.Cross(normal, Vector3.forward);
        axisU.Normalize();

        Vector3 axisV = Vector3.Cross(normal, axisU).normalized;

        Vector3 approxCenter = Vector3.zero;
        for (int i = 0; i < uniquePoints.Count; i++) approxCenter += uniquePoints[i];
        approxCenter /= uniquePoints.Count;

        uniquePoints.Sort((a, b) =>
        {
            Vector3 da = a - approxCenter;
            Vector3 db = b - approxCenter;

            float angleA = Mathf.Atan2(Vector3.Dot(da, axisV), Vector3.Dot(da, axisU));
            float angleB = Mathf.Atan2(Vector3.Dot(db, axisV), Vector3.Dot(db, axisU));

            if (float.IsNaN(angleA) || float.IsNaN(angleB)) return 0;

            return angleA.CompareTo(angleB);
        });

        SubdividePerimeterLoop(uniquePoints, Mathf.Max(1, perimeterSubdivisions), smoothPerimeter);

        if (smoothPerimeter.Count < 3) {
            waterMeshFilter.sharedMesh = originalMesh;
            return;
        }

        Vector3 center = ComputePolygonCentroid(smoothPerimeter, approxCenter, axisU, axisV);

        if (!IsFiniteVector3(center)) {
            waterMeshFilter.sharedMesh = originalMesh;
            return;
        }

        int totalVertexCount = cachedOriginalVertices.Length + smoothPerimeter.Count + 1;

        if (generatedVertices == null || generatedVertices.Length != totalVertexCount) {
            generatedVertices = new Vector3[totalVertexCount];
            generatedNormals = new Vector3[totalVertexCount];
            generatedUV = new Vector2[totalVertexCount];
        }

        for (int i = 0; i < cachedOriginalVertices.Length; i++) {
            generatedVertices[i] = cachedOriginalVertices[i];

            if (cachedOriginalNormals != null && cachedOriginalNormals.Length == cachedOriginalVertices.Length)
                generatedNormals[i] = cachedOriginalNormals[i];

            if (cachedOriginalUV != null && cachedOriginalUV.Length == cachedOriginalVertices.Length)
                generatedUV[i] = cachedOriginalUV[i];
        }

        Vector3 localNormal = meshTransform.worldToLocalMatrix.transpose.MultiplyVector(normal);

        if (!IsFiniteVector3(localNormal) || localNormal.sqrMagnitude < 0.000001f) localNormal = Vector3.up;
        else localNormal.Normalize();

        Vector3 verticalOffset = -normal * surfaceVerticalOverlap;

        Vector3 localCenter = meshTransform.InverseTransformPoint(center + verticalOffset);
        if (!IsFiniteVector3(localCenter)) {
            waterMeshFilter.sharedMesh = originalMesh;
            return;
        }

        int centerIndex = cachedOriginalVertices.Length;
        generatedVertices[centerIndex] = localCenter;
        generatedNormals[centerIndex] = localNormal;
        generatedUV[centerIndex] = new Vector2(0.5f, 0.5f);

        float maxRadius = 0.0001f;
        for (int i = 0; i < smoothPerimeter.Count; i++) {
            float dist = (smoothPerimeter[i] - center).magnitude;
            if (dist > maxRadius) maxRadius = dist;
        }

        float invDiameter = (0.5f / maxRadius) * surfaceUVScale;

        for (int i = 0; i < smoothPerimeter.Count; i++) {
            int vertexIndex = cachedOriginalVertices.Length + i + 1;

            Vector3 radialDir = smoothPerimeter[i] - center;
            float radialLen = radialDir.magnitude;
            Vector3 expandedWorldPoint = smoothPerimeter[i] + verticalOffset;
            Vector3 worldRadialUnit = Vector3.zero;

            if (radialLen > 1e-6f) {
                worldRadialUnit = radialDir / radialLen;
                if (surfaceRadialOverlap > 0f) expandedWorldPoint += worldRadialUnit * surfaceRadialOverlap;
            }

            Vector3 localPoint = meshTransform.InverseTransformPoint(expandedWorldPoint);

            if (!IsFiniteVector3(localPoint)) {
                waterMeshFilter.sharedMesh = originalMesh;
                return;
            }

            generatedVertices[vertexIndex] = localPoint;

            if (rimNormalSmoothing > 0f && worldRadialUnit.sqrMagnitude > 0.5f) {
                Vector3 blendedWorldNormal = Vector3.Slerp(normal, worldRadialUnit, rimNormalSmoothing * 0.4f).normalized;
                Vector3 localRimNormal = meshTransform.worldToLocalMatrix.transpose.MultiplyVector(blendedWorldNormal);
                generatedNormals[vertexIndex] = (IsFiniteVector3(localRimNormal) && localRimNormal.sqrMagnitude > 1e-6f) ? localRimNormal.normalized : localNormal;
            } else {
                generatedNormals[vertexIndex] = localNormal;
            }

            generatedUV[vertexIndex] = new Vector2(0.5f + Vector3.Dot(radialDir, axisU) * invDiameter, 0.5f + Vector3.Dot(radialDir, axisV) * invDiameter);
        }

        surfaceTriangles.Clear();

        for (int i = 0; i < smoothPerimeter.Count; i++) {
            int next = (i + 1) % smoothPerimeter.Count;

            int idxCurrent = cachedOriginalVertices.Length + i + 1;
            int idxNext = cachedOriginalVertices.Length + next + 1;

            Vector3 edge1 = smoothPerimeter[next] - center;
            Vector3 edge2 = smoothPerimeter[i] - center;
            Vector3 faceNormal = Vector3.Cross(edge1, edge2);

            if (Vector3.Dot(faceNormal, normal) >= 0f) {
                surfaceTriangles.Add(centerIndex);
                surfaceTriangles.Add(idxNext);
                surfaceTriangles.Add(idxCurrent);
            } else {
                surfaceTriangles.Add(centerIndex);
                surfaceTriangles.Add(idxCurrent);
                surfaceTriangles.Add(idxNext);
            }
        }

        if (surfaceTrianglesArray == null || surfaceTrianglesArray.Length != surfaceTriangles.Count)
            surfaceTrianglesArray = new int[surfaceTriangles.Count];

        surfaceTriangles.CopyTo(surfaceTrianglesArray);

        generatedMesh.Clear();

        generatedMesh.vertices = generatedVertices;
        generatedMesh.normals = generatedNormals;
        generatedMesh.uv = generatedUV;

        generatedMesh.subMeshCount = 2;

        generatedMesh.SetTriangles(cachedOriginalTriangles, 0);
        generatedMesh.SetTriangles(surfaceTrianglesArray, 1);

        generatedMesh.RecalculateBounds();

        waterMeshFilter.sharedMesh = generatedMesh;
    }

    void AddIntersection(Vector3 a, Vector3 b, float level, Vector3 normal, List<Vector3> points) {
        float da = Vector3.Dot(a, normal) - level;
        float db = Vector3.Dot(b, normal) - level;

        const float onPlaneEps = 1e-6f;

        bool aOnPlane = Mathf.Abs(da) <= onPlaneEps;
        bool bOnPlane = Mathf.Abs(db) <= onPlaneEps;

        if (aOnPlane || bOnPlane) {
            if (aOnPlane && IsFiniteVector3(a)) points.Add(a);
            if (bOnPlane && IsFiniteVector3(b)) points.Add(b);
            return;
        }

        if ((da < 0f && db > 0f) || (da > 0f && db < 0f)) {
            float denom = da - db;
            float t = Mathf.Clamp01(da / denom);
            Vector3 hit = Vector3.Lerp(a, b, t);
            if (IsFiniteVector3(hit)) points.Add(hit);
        }
    }

    static void SubdividePerimeterLoop(List<Vector3> loop, int subdivisions, List<Vector3> output) {
        output.Clear();
        int n = loop.Count;
        if (n < 3) return;

        if (subdivisions <= 1) {
            for (int i = 0; i < n; i++) output.Add(loop[i]);
            return;
        }
        for (int i = 0; i < n; i++) {
            Vector3 p0 = loop[(i - 1 + n) % n];
            Vector3 p1 = loop[i];
            Vector3 p2 = loop[(i + 1) % n];
            Vector3 p3 = loop[(i + 2) % n];

            for (int s = 0; s < subdivisions; s++) {
                float t = (float)s / subdivisions;
                output.Add(EvaluateCatmullRom(p0, p1, p2, p3, t));
            }
        }
    }

    static Vector3 EvaluateCatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t) {
        float t2 = t * t;
        float t3 = t2 * t;

        return 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    Vector3 ComputePolygonCentroid(List<Vector3> orderedPoints, Vector3 fallbackCenter, Vector3 axisU, Vector3 axisV) {
        int n = orderedPoints.Count;
        if (n < 3) return fallbackCenter;

        float doubleArea = 0f;
        float cx = 0f;
        float cy = 0f;

        Vector3 origin = orderedPoints[0];

        for (int i = 0; i < n; i++) {
            Vector3 p0 = orderedPoints[i] - origin;
            Vector3 p1 = orderedPoints[(i + 1) % n] - origin;

            float x0 = Vector3.Dot(p0, axisU);
            float y0 = Vector3.Dot(p0, axisV);
            float x1 = Vector3.Dot(p1, axisU);
            float y1 = Vector3.Dot(p1, axisV);

            float cross = x0 * y1 - x1 * y0;
            doubleArea += cross;
            cx += (x0 + x1) * cross;
            cy += (y0 + y1) * cross;
        }

        if (Mathf.Abs(doubleArea) < 1e-8f) return fallbackCenter;

        float invThreeArea = 1f / (3f * doubleArea);
        return origin + axisU * (cx * invThreeArea) + axisV * (cy * invThreeArea);
    }

    private Vector3 GetSafeLocalUp() {
        Vector3 localUp = tube.InverseTransformDirection(Vector3.up);
        if (!IsFiniteVector3(localUp) || localUp.sqrMagnitude < 0.000001f) return Vector3.up;

        return localUp.normalized;
    }

    private void ResetSimulationState() {
        waterNormal = GetSafeLocalUp();
        waterNormalVelocity = Vector3.zero;
        previousWaterNormal = waterNormal;

        previousTubePosition = tube.position;
        previousLinearVelocity = Vector3.zero;
        hasPreviousLinearVelocity = false;

        previousTubeRotation = tube.rotation;
        angularVelocity = Vector3.zero;

        secondarySlosh = Vector3.zero;
        secondarySloshVelocity = Vector3.zero;
        surfaceWavePhase = 0f;
    }

    private static bool IsFiniteFloat(float value) {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private static bool IsFiniteVector3(Vector3 v) {
        return IsFiniteFloat(v.x) && IsFiniteFloat(v.y) && IsFiniteFloat(v.z);
    }

    private static bool IsFiniteColor(Color c) {
        return IsFiniteFloat(c.r) && IsFiniteFloat(c.g) && IsFiniteFloat(c.b) && IsFiniteFloat(c.a);
    }

    void OnDestroy() {
        if (generatedMesh != null) Destroy(generatedMesh);

        if (runtimeLiquidMaterial != null) Destroy(runtimeLiquidMaterial);
        if (runtimeSurfaceMaterial != null) Destroy(runtimeSurfaceMaterial);
    }

    public Color CurrentWaterColor {
        get { return currentWaterColor; }
    }

    public void HideWater() {
        waterRenderer.enabled = false;
    }
}