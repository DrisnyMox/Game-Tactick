/// <summary>
/// Настройки формы лица, ползунки редактора. Имя — это имя формы (blend shape) в меше тела,
/// номер — место в сохранении (FaceLook.shapes): новые добавлять только в конец.
/// </summary>
public enum FaceShape
{
    FaceWidth, Cheekbones, Cheeks, Forehead, BrowRidge,
    EyeSize, EyeSpacing, EyeHeight, EyeDepth, EyeTilt, EyeOpen,
    NoseLength, NoseTip, NoseTipUp, NoseWidth, NoseBridgeWidth, NoseBridge,
    JawWidth, JawHeight, ChinLength, ChinWidth, ChinForward,
    MouthWidth, MouthHeight, MouthForward, UpperLip, LowerLip, MouthCorners,
    MouthSize, LipBow, LipSides, LipLine
}
