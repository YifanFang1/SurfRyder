using UnityEngine;
using UnityEngine.UI;

// Put this on the root Canvas (or any parent object) of a screen.
// It finds every Button underneath it, including inactive ones, and plays UI-click when any is pressed.
public class UIButtonSound : MonoBehaviour
{
    void Start()
    {
        foreach (Button button in GetComponentsInChildren<Button>(true))
        {
            button.onClick.AddListener(PlayClick);
        }
    }

    void PlayClick()
    {
        if (AudioManager.Instance != null)
            AudioManager.Instance.PlaySFX(AudioNames.UIClick);
    }
}
