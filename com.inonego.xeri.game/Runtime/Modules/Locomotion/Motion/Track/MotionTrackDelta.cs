/* BLOCK_HEADER_BEGIN =======================================================================
파일명 : MotionTrackDelta.cs
수정일 : 2026-12-02

# 설명
MotionTrack을 한 번 평가한 결과(위치 변위, 자세 변화, 총 회전량)를 담는 값 형식을 정의한다.

# 특이사항, 제약사항
모든 값은 Track이 저작된 시작 기준 고정 좌표에서 본 값이다. 월드로 놓는 일은 호출하는 쪽이 앵커 회전으로 한다.
Rotation은 자세 변화이며 q와 -q는 같은 자세다. 몇 바퀴 돌았는지는 Rotation이 아니라 Travel이 말하며, Travel은 방향을 담지 않는다.
필드를 늘려도 기존 필드의 의미는 바꾸지 않는다.
========================================================================= BLOCK_HEADER_END */

using UnityEngine;

namespace inonego.Xeri.Game.Motion
{
    // ============================================================
    /// <summary>
    /// MotionTrack을 한 번 평가한 결과.
    /// </summary>
    // ============================================================
    public readonly struct MotionTrackDelta
    {

    #region 필드

        // ------------------------------------------------------------
        /// <summary>
        /// 시작 기준 고정 좌표에서 본 위치 변위.
        /// </summary>
        // ------------------------------------------------------------
        public readonly Vector3 Position;

        // ------------------------------------------------------------
        /// <summary>
        /// 자세 변화. 몇 바퀴를 돌았어도 접히지 않으며 q와 -q는 같은 자세다.
        /// </summary>
        // ------------------------------------------------------------
        public readonly Quaternion Rotation;

        // ------------------------------------------------------------
        /// <summary>
        /// 총 회전량(라디안, 0 이상). 방향이 반대로 바뀐 회전도 모두 더한다.
        /// </summary>
        // ------------------------------------------------------------
        public readonly float Travel;

    #endregion

    #region 생성

        internal MotionTrackDelta(Vector3 position, Quaternion rotation, float travel)
        {
            Position = position;
            Rotation = rotation;
            Travel = travel;
        }

    #endregion

    }
}
