/* BLOCK_HEADER_BEGIN =======================================================================
파일명 : TEST_MotionFeedback.cs
수정일 : 2026-11-26

# 설명
MotionFeedback의 차단 법선 보관과 벽 방향 성분 제거(RemoveBlocked)를 법선이 둘 이상인 경우까지 검증한다.

# 특이사항, 제약사항
단일 벽과 직각 모서리의 기본 동작은 TEST_MotionModel의 사용처 도구 묶음이 확인하므로 여기서는 법선이 셋 이상이거나 나란한 경우를 다룬다.

# 테스트 구성
 N: 법선 보관 (Normals)
 R: 벽 방향 성분 제거 (RemoveBlocked)
========================================================================= BLOCK_HEADER_END */

using System;

using UnityEngine;

using NUnit;
using NUnit.Framework;

using inonego;
using inonego.Xeri;
using inonego.Xeri.Game;
using inonego.Xeri.Game.Motion;

namespace inonego.Xeri.Game.TEST.EDIT._Motion
{
    // ============================================================
    /// <summary>
    /// 차단 법선과 벽 방향 성분 제거를 검증합니다.
    /// </summary>
    // ============================================================
    public sealed class TEST_MotionFeedback
    {

    #region 헬퍼

        private static MotionFeedback Walls(params Vector3[] normals)
        {
            var feedback = MotionFeedback.None;

            for (var index = 0; index < normals.Length; index++)
            {
                feedback = feedback.WithBlockingNormal(normals[index]);
            }

            return feedback;
        }

        private static void AssertVector(Vector3 expected, Vector3 actual, float tolerance = 1e-4f)
        {
            Assert.That((expected - actual).magnitude, Is.LessThan(tolerance * (1f + expected.magnitude)), $"expected {expected} but was {actual}");
        }

    #endregion

    #region N: 법선 보관

        // ------------------------------------------------------------
        /// <summary>
        /// 법선은 정규화해 최대 4개까지 보관하고, 비유한·영 법선은 무시합니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionFeedback_법선은정규화해4개까지보관()
        {
            var feedback = Walls
            (
                new Vector3(0f, 3f, 0f), new Vector3(float.NaN, 0f, 0f), Vector3.zero, new Vector3(2f, 0f, 0f),
                Vector3.right, Vector3.forward, Vector3.back, Vector3.left
            );

            Assert.That(feedback.BlockingNormalCount, Is.EqualTo(MotionFeedback.MAX_BLOCKING_NORMALS));
            AssertVector(Vector3.up, feedback.GetBlockingNormal(0));
            AssertVector(Vector3.right, feedback.GetBlockingNormal(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => feedback.GetBlockingNormal(4));
        }

    #endregion

    #region R: 벽 방향 성분 제거

        // ------------------------------------------------------------
        /// <summary>
        /// 세 벽이 모서리를 이루면 멈추고, 나란한 두 벽은 틈을 따라 미끄러집니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionFeedback_모서리는멈추고틈은미끄러짐()
        {
            var corner = Walls(Vector3.right, Vector3.up, Vector3.forward);

            AssertVector(Vector3.zero, corner.RemoveBlocked(new Vector3(-1f, -2f, -3f)));

            var slot = Walls(Vector3.right, Vector3.left);

            AssertVector(new Vector3(0f, 1f, 3f), slot.RemoveBlocked(new Vector3(-2f, 1f, 3f)));
        }

        // ------------------------------------------------------------
        /// <summary>
        /// 벽에서 멀어지는 속도와 벽이 없는 경우는 그대로 돌려줍니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionFeedback_멀어지는속도는그대로()
        {
            var velocity = new Vector3(3f, 2f, -1f);

            Assert.That(MotionFeedback.None.RemoveBlocked(velocity), Is.EqualTo(velocity));
            Assert.That(Walls(Vector3.right, Vector3.up).RemoveBlocked(velocity), Is.EqualTo(velocity));
        }

    #endregion

    }
}
