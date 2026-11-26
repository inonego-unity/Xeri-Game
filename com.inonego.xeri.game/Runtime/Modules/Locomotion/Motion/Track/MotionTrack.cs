/* BLOCK_HEADER_BEGIN =======================================================================
파일명 : MotionTrack.cs
수정일 : 2026-12-04

# 설명
루트 모션처럼 시간에 따른 Actor 기준 변위를 담는 불변 Track 데이터와 구간 평가를 정의한다.
위치와 회전을 모두 시작 기준 누적 변위로 담는다. 회전은 회전 벡터(축 × 라디안)의 누적 샘플이다.

# 특이사항, 제약사항
Motion Model은 Track을 모른다. 재생 시간·재생 속도·종료는 사용처가 갖고, 평가한 속도를 Modifier 값으로 넣는다.
Animator 없이 평가하므로 서버에서도 같은 입력이면 같은 결과가 나온다(비트 단위 일치까지 보장하지는 않는다).
EvaluateVelocity의 anchor는 재생을 시작할 때의 Body 회전이다. 재생 중 계속 같은 값을 넘기며, Body 축이 로컬 +Y 위, +Z 앞과 다르면 오프셋 회전을 곱해 넘긴다.
한 칸 안은 일정한 축과 각속도로 돌고 칸 길이에 각도 제한이 없다. Yaw 각도(도)나 방향(Quaternion) 샘플은 FromYaw·FromRotations가 누적 회전 벡터로 바꿔 담는다. 방향 샘플은 연속한 두 샘플 사이를 짧은 쪽 회전으로 읽으므로 180도 미만이어야 한다.
Evaluate는 구간이 걸친 샘플 칸마다 부분 회전을 이어 곱하므로 구간 길이와 회전 크기에 상관없이 자세가 정확하다. 구간을 나눌 필요가 없고 비용은 걸친 칸 수에 비례한다. 몇 바퀴 돌았는지는 자세가 아니라 Travel이 준다.
EvaluateVelocity의 각속도는 자세 변화를 짧은 쪽 회전 벡터로 바꾼 값이다. 한 Tick의 회전이 180도 이상이면 크기가 접히거나 방향이 정해지지 않으므로 Tick을 나누는 것은 Tick 루프의 몫이다.
시점이 NaN이거나 anchor가 영·비유한이면 ArgumentOutOfRangeException이고, 크기가 1이 아닌 anchor는 정규화해 쓴다.
Track 데이터를 만드는 일(AnimationClip 굽기, 데이터 테이블 조회)은 사용처 책임이다.
========================================================================= BLOCK_HEADER_END */

using System;

using UnityEngine;

using inonego;
using inonego.Xeri;
using inonego.Xeri.Primitive;

namespace inonego.Xeri.Game.Motion
{
    // ============================================================
    /// <summary>
    /// <br/> 일정 간격으로 샘플링한 Actor 기준 누적 변위와 회전.
    /// <br/> 위치는 Actor 로컬(+Z 전방, +Y 위) 기준이다.
    /// </summary>
    // ============================================================
    public sealed class MotionTrack
    {

    #region 필드

        // ------------------------------------------------------------
        /// <summary>
        /// 초당 샘플 수.
        /// </summary>
        // ------------------------------------------------------------
        public float SampleRate { get; }

        // ------------------------------------------------------------
        /// <summary>
        /// Track 길이(초).
        /// </summary>
        // ------------------------------------------------------------
        public float Length { get; }

        // ------------------------------------------------------------
        /// <summary>
        /// 회전 샘플을 담았는지 여부.
        /// </summary>
        // ------------------------------------------------------------
        public bool HasRotation
        {
            get
            {
                return rotationVectors.Length != 0;
            }
        }

        private readonly Vector3[] positions;
        private readonly Vector3[] rotationVectors;

    #endregion

    #region 생성

        // --------------------------------------------------------------------------------
        /// <summary>
        /// <br/> 샘플을 복사해 Track을 만든다.
        /// <br/> 회전은 위치와 같은 Actor 시작 기준의 누적 회전 벡터(축 × 라디안)다.
        /// <br/> 인접한 두 값의 차이가 그 칸의 회전이며, 각 샘플의 방향을 회전 벡터로 바꾼 값이 아니다.
        /// <br/> 여러 축이 섞인 방향 샘플은 FromRotations에 넘긴다.
        /// <br/> 회전을 생략하면 회전 변위가 없는 Track이다.
        /// </summary>
        // --------------------------------------------------------------------------------
        public MotionTrack(float sampleRate, ReadOnlySpan<Vector3> positions, ReadOnlySpan<Vector3> rotationVectors = default)
        {
            if (!sampleRate.IsFinite() || sampleRate <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate));
            }

            if (positions.Length < 2)
            {
                throw new ArgumentException("Track은 샘플이 두 개 이상 필요합니다.", nameof(positions));
            }

            if (rotationVectors.Length != 0 && rotationVectors.Length != positions.Length)
            {
                throw new ArgumentException("회전 샘플 수가 위치 샘플 수와 다릅니다.", nameof(rotationVectors));
            }

            CheckFinite(positions, nameof(positions));
            CheckFinite(rotationVectors, nameof(rotationVectors));

            SampleRate = sampleRate;
            Length = (positions.Length - 1) / sampleRate;
            this.positions = positions.ToArray();
            this.rotationVectors = rotationVectors.ToArray();
        }

        // ------------------------------------------------------------
        /// <summary>
        /// <br/> Yaw 각도(도) 샘플로 Track을 만든다.
        /// <br/> Yaw는 시작 기준 누적 각도이며 Actor의 Up(+Y) 축 회전이다.
        /// <br/> 샘플 간격과 한 칸 안의 각도에 제한이 없다.
        /// </summary>
        // ------------------------------------------------------------
        public static MotionTrack FromYaw(float sampleRate, ReadOnlySpan<Vector3> positions, ReadOnlySpan<float> yawDegrees)
        {
            if (yawDegrees.Length != positions.Length)
            {
                throw new ArgumentException("Yaw 샘플 수가 위치 샘플 수와 다릅니다.", nameof(yawDegrees));
            }

            var vectors = new Vector3[yawDegrees.Length];

            for (var index = 0; index < yawDegrees.Length; index++)
            {
                if (!yawDegrees[index].IsFinite())
                {
                    throw new ArgumentException("Yaw 샘플은 유한해야 합니다.", nameof(yawDegrees));
                }

                vectors[index] = new Vector3(0f, yawDegrees[index] * Mathf.Deg2Rad, 0f);
            }

            return new MotionTrack(sampleRate, positions, vectors);
        }

        // --------------------------------------------------------------------------------
        /// <summary>
        /// <br/> 방향(Quaternion) 샘플로 Track을 만든다.
        /// <br/> 방향은 위치와 같은 Actor 시작 기준의 누적 방향이며 정규화해 읽는다.
        /// <br/> 연속한 두 샘플 사이를 짧은 쪽 회전으로 읽으므로 각각 180도 미만이어야 한다.
        /// <br/> Pitch·Roll을 포함한 3축 회전을 담는다.
        /// </summary>
        // --------------------------------------------------------------------------------
        public static MotionTrack FromRotations(float sampleRate, ReadOnlySpan<Vector3> positions, ReadOnlySpan<Quaternion> rotations)
        {
            if (rotations.Length != positions.Length)
            {
                throw new ArgumentException("회전 샘플 수가 위치 샘플 수와 다릅니다.", nameof(rotations));
            }

            var vectors = new Vector3[rotations.Length];
            var previous = new Quaternion(0f, 0f, 0f, 1f);

            for (var index = 0; index < rotations.Length; index++)
            {
                if (!rotations[index].TryNormalize(out var unit))
                {
                    throw new ArgumentException("회전 샘플은 유한한 비영 회전이어야 합니다.", nameof(rotations));
                }

                // 시작 기준 누적 방향의 변화는 q(다음) · q(이전)⁻¹이다.
                if (index > 0)
                {
                    vectors[index] = vectors[index - 1] + (unit * Quaternion.Inverse(previous)).ToRotationVector();
                }

                previous = unit;
            }

            return new MotionTrack(sampleRate, positions, vectors);
        }

        // 비유한 샘플이 있으면 평가 결과가 Body에 그대로 전달되므로 생성 시 거절한다.
        private static void CheckFinite(ReadOnlySpan<Vector3> samples, string name)
        {
            for (var index = 0; index < samples.Length; index++)
            {
                if (!samples[index].IsFinite())
                {
                    throw new ArgumentException("Track 샘플은 유한해야 합니다.", name);
                }
            }
        }

    #endregion

    #region 평가

        // ----------------------------------------------------------------------
        /// <summary>
        /// <br/> 두 시점 사이의 위치 변위, 자세 변화, 총 회전량을 계산한다.
        /// <br/> 시점은 [0, Length]로 제한하고 거꾸로면 위치와 자세가 반대다.
        /// <br/> 구간 길이와 회전 크기에 제한이 없으며 걸친 샘플 칸 수에 비례해 계산한다.
        /// </summary>
        // ----------------------------------------------------------------------
        public void Evaluate(float from, float to, out MotionTrackDelta delta)
        {
            CheckTimes(from, to);

            var position = SamplePosition(to) - SamplePosition(from);

            if (!HasRotation)
            {
                delta = new MotionTrackDelta(position, Quaternion.identity, 0f);

                return;
            }

            var rotation = EvaluateRotation(from, to, out var travel);

            delta = new MotionTrackDelta(position, rotation, travel);
        }

        // --------------------------------------------------------------------------------
        /// <summary>
        /// <br/> 두 시점 사이의 변위를 delta초 동안의 월드 선속도·각속도(rad/s)로 바꾼다.
        /// <br/> 위치 변위와 자세 변화는 anchor로 월드에 놓는다.
        /// <br/> anchor는 재생을 시작할 때의 Body 회전이며 재생 중 같은 값을 넘긴다.
        /// <br/> Yaw는 Actor의 Up(+Y) 축 회전이므로 anchor의 로컬 +Y가 Body의 Up이다.
        /// <br/> 각속도는 짧은 쪽 회전 벡터이므로 한 Tick의 회전은 180도 미만이어야 한다.
        /// </summary>
        // --------------------------------------------------------------------------------
        public void EvaluateVelocity
        (
            float from, float to, float delta, Quaternion anchor,
            out Vector3 linear, out Vector3 angular
        )
        {
            if (!delta.IsFinite() || delta <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(delta));
            }

            CheckTimes(from, to);

            // 크기가 1이 아닌 회전은 속도를 늘리거나 줄이므로 정규화해 쓴다.
            if (!anchor.TryNormalize(out anchor))
            {
                throw new ArgumentOutOfRangeException(nameof(anchor));
            }

            Evaluate(from, to, out var change);

            linear = anchor * change.Position / delta;
            angular = anchor * change.Rotation.ToRotationVector() / delta;
        }

    #endregion

    #region 표본 계산

        // 시점이 NaN이면 샘플 위치를 정수로 바꾸는 단계에서 범위 밖 접근이 되므로 먼저 거절한다.
        private static void CheckTimes(float from, float to)
        {
            if (float.IsNaN(from))
            {
                throw new ArgumentOutOfRangeException(nameof(from));
            }

            if (float.IsNaN(to))
            {
                throw new ArgumentOutOfRangeException(nameof(to));
            }
        }

        private void Locate(float time, out int index, out float weight)
        {
            var clamped = Mathf.Clamp(time, 0f, Length);
            var position = clamped * SampleRate;
            var last = positions.Length - 2;

            index = Math.Min((int)position, last);
            weight = position - index;
        }

        private Vector3 SamplePosition(float time)
        {
            Locate(time, out var index, out var weight);

            return Vector3.LerpUnclamped(positions[index], positions[index + 1], weight);
        }

        private Vector3 SampleRotationVector(float time)
        {
            Locate(time, out var index, out var weight);

            return Vector3.LerpUnclamped(rotationVectors[index], rotationVectors[index + 1], weight);
        }

    #endregion

    #region 회전 계산

        // index번 샘플 칸의 회전 벡터.
        private Vector3 Segment(int index)
        {
            return rotationVectors[index + 1] - rotationVectors[index];
        }

        // 두 시점 사이의 자세 변화와 총 회전량. 걸친 칸마다 부분 회전을 순서대로 이어 곱한다.
        // 한 칸 안이면 칸 회전의 비율이다. 시점이 거꾸로면 역회전이다. 회전 샘플이 있을 때만 부른다.
        private Quaternion EvaluateRotation(float from, float to, out float travel)
        {
            if (to < from)
            {
                return Quaternion.Inverse(EvaluateRotation(to, from, out travel));
            }

            Locate(from, out var first, out var firstWeight);
            Locate(to, out var last, out var lastWeight);

            if (first == last)
            {
                var inside = Segment(first) * (lastWeight - firstWeight);

                travel = inside.magnitude;

                return QuaternionHelper.FromRotationVector(inside);
            }

            var part = Segment(first) * (1f - firstWeight);
            var composed = QuaternionHelper.FromRotationVector(part);

            travel = part.magnitude;

            for (var index = first + 1; index < last; index++)
            {
                part = Segment(index);
                composed = QuaternionHelper.FromRotationVector(part) * composed;
                travel += part.magnitude;
            }

            part = Segment(last) * lastWeight;
            composed = QuaternionHelper.FromRotationVector(part) * composed;
            travel += part.magnitude;

            // 곱하며 쌓인 크기 오차를 마지막에 한 번 바로잡는다.
            return composed.normalized;
        }

    #endregion

    }
}
