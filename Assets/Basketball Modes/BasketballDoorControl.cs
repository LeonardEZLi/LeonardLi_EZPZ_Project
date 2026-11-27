using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

public sealed class BasketballDoorControl : MonoBehaviour
{
    [SerializeField] private GameObject door;
    [SerializeField] private GameObject outsideButton;
    [SerializeField] private GameObject insideButton;
    [SerializeField] private float openDuration = 6f;

    private Coroutine closeRoutine;
    private AudioSource doorBell;

    public void Open()
    {
        if (door == null || !door.activeSelf) return;
        PulseDoorControllers();
        AudioSource buttonSound = outsideButton != null
            ? outsideButton.GetComponent<AudioSource>() : null;
        if (buttonSound != null && buttonSound.clip != null)
        {
            if (doorBell == null)
            {
                doorBell = gameObject.AddComponent<AudioSource>();
                doorBell.playOnAwake = false;
                doorBell.spatialBlend = buttonSound.spatialBlend;
                doorBell.volume = buttonSound.volume;
            }
            doorBell.PlayOneShot(buttonSound.clip);
        }
        door.SetActive(false);
        if (outsideButton != null) outsideButton.SetActive(false);
        if (insideButton != null) insideButton.SetActive(false);
        if (closeRoutine != null) StopCoroutine(closeRoutine);
        closeRoutine = StartCoroutine(CloseAfterDelay());
    }

    private static void PulseDoorControllers()
    {
        if (!XRSettings.isDeviceActive) return;
        List<InputDevice> controllers = new List<InputDevice>();
        InputDevices.GetDevicesWithCharacteristics(
            InputDeviceCharacteristics.Controller, controllers);
        foreach (InputDevice device in controllers)
            if (device.TryGetHapticCapabilities(out HapticCapabilities capabilities) &&
                capabilities.supportsImpulse && capabilities.numChannels > 0)
                device.SendHapticImpulse(0, 0.72f, 0.08f);
    }

    private IEnumerator CloseAfterDelay()
    {
        yield return new WaitForSeconds(openDuration);
        while (PlayerInDoorway())
            yield return new WaitForSeconds(0.25f);
        if (door != null) door.SetActive(true);
        if (outsideButton != null) outsideButton.SetActive(true);
        if (insideButton != null) insideButton.SetActive(true);
        closeRoutine = null;
    }

    private static bool PlayerInDoorway()
    {
        foreach (CharacterController player in
                 Object.FindObjectsByType<CharacterController>())
        {
            Vector3 position = player.transform.position;
            if (Mathf.Abs(position.x) < 2.65f &&
                Mathf.Abs(position.z + 34.2f) < 0.85f)
                return true;
        }
        return false;
    }
}
