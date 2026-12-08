using UnityEngine;
using UnityEngine.UI;

public class CharacterObject : MonoBehaviour
{
    public int object_num;
    public float move_time;
    public CharacterViewManager characterViewManager;
    public CharacterData characterData;
    public void Initialize(CharacterViewManager Manager, CharacterData Data, int character_id)
    {
        characterViewManager = Manager;
        characterData = Data;
        Image character_image = this.GetComponent<Image>();
        if(character_image != null)
        {
            character_image.sprite = characterData.characters[character_id].default_sprite_mini;
        }
    }
    public void Move(int moved_object_num, Vector2 new_position)
    {
        if (moved_object_num != object_num) return;
        StopAllCoroutines();
        StartCoroutine(Slide(transform, new_position, move_time));
    }

    public static System.Collections.IEnumerator Slide(Transform piece, Vector2 destination, float duration)
    {
        var origin = piece.position;
        for (float elapsed = 0; elapsed < duration; elapsed += Time.unscaledDeltaTime)
        {
            piece.position = Vector2.Lerp(origin, destination, elapsed / duration);
            yield return null;
        }
        piece.position = destination;
    }
}
