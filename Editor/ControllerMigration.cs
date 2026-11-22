using Retro.Movement;
using UnityEditor;
using UnityEngine;

namespace FirstPerson.Editor
{
    /// <summary>Persist one-time legacy tuning and optional prototype presentation on a selected player.</summary>
    public static class ControllerMigration
    {
        [MenuItem("Tools/Retro/Upgrade Selected Controller")]
        public static void UpgradeSelected()
        {
            if (Selection.activeGameObject != null) Upgrade(Selection.activeGameObject, true);
        }

        public static void Upgrade(GameObject player, bool prototypePresentation)
        {
            var adapter = player.GetComponent<PlayerControlAdapter>();
            if (adapter == null) return;
            var motor = player.GetComponent<PlayerMovementMotor>();
            if (motor == null) motor = Undo.AddComponent<PlayerMovementMotor>(player);
            Undo.RecordObject(motor, "Import shared movement tuning");
            adapter.InitializeMotor();
            EditorUtility.SetDirty(motor);
            if (PrefabUtility.IsPartOfPrefabInstance(motor)) PrefabUtility.RecordPrefabInstancePropertyModifications(motor);

            // Only disable an exact duplicate of the locomotion capsule; leave triggers/hitboxes intact.
            var controller = player.GetComponent<CharacterController>();
            foreach (var capsule in player.GetComponents<CapsuleCollider>())
            {
                if (capsule.isTrigger || capsule.direction != 1 || !Mathf.Approximately(capsule.height, controller.height) ||
                    !Mathf.Approximately(capsule.radius, controller.radius) || (capsule.center - controller.center).sqrMagnitude > 0.000001f) continue;
                Undo.RecordObject(capsule, "Disable duplicate locomotion collider");
                capsule.enabled = false;
                EditorUtility.SetDirty(capsule);
                if (PrefabUtility.IsPartOfPrefabInstance(capsule)) PrefabUtility.RecordPrefabInstancePropertyModifications(capsule);
            }

            Transform body = player.transform.Find("Body");
            if (!prototypePresentation || body == null || body.GetComponentInChildren<Animator>() != null || body.GetComponent<MeshFilter>() == null) return;
            Mesh mesh = body.GetComponent<MeshFilter>().sharedMesh;
            if (mesh == null || mesh.name != "Capsule") return;
            var presentation = player.GetComponent<CharacterStancePresentation>();
            if (presentation == null) presentation = Undo.AddComponent<CharacterStancePresentation>(player);
            var serialized = new SerializedObject(presentation);
            serialized.FindProperty("_capsuleVisual").objectReferenceValue = body;
            serialized.ApplyModifiedProperties();

            if (body.Find("FacingMarker") == null)
            {
                var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Undo.RegisterCreatedObjectUndo(marker, "Add prototype facing marker");
                marker.name = "FacingMarker";
                marker.transform.SetParent(body, false);
                marker.transform.localPosition = new Vector3(0, 0.35f, 0.65f);
                marker.transform.localScale = new Vector3(0.4f, 0.2f, 0.6f);
                Undo.DestroyObjectImmediate(marker.GetComponent<Collider>());
                var bodyRenderer = body.GetComponent<Renderer>();
                if (bodyRenderer != null) marker.GetComponent<Renderer>().sharedMaterial = bodyRenderer.sharedMaterial;
            }
            EditorUtility.SetDirty(player);
        }
    }
}
