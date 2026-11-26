/* BLOCK_HEADER_BEGIN =======================================================================
파일명 : TEST_MotionTrack.cs
수정일 : 2026-12-02

# 설명
루트 모션 Track의 구간 평가(Yaw·방향 샘플·직접 생성), 샘플 경계를 넘는 합성, 총 회전량, 축 오프셋, 입력 검증을 검증한다.

# 특이사항, 제약사항
Unity 네이티브 호출 없이 계산한다(회전은 테스트 안의 managed 도우미로 만든다).
Yaw Track의 기본 평가는 TEST_MotionModel의 사용처 도구 묶음이 이미 확인하므로 같은 데이터로 방향 샘플과 비교만 한다.
기대 값은 Track과 별개로 정의대로 계산한다(샘플 칸마다 증분을 비율로 더하고 구면 보간한 방향을 곱한다).

# 테스트 구성
 Y: Yaw Track과 방향 샘플 Track의 일치, 한 칸 안의 Yaw 각도 제한 없음 (Yaw)
 R: 3축 회전 (Rotation)
 B: 샘플 경계를 넘는 평가와 큰 회전 (Boundary)
 M: 총 회전량 (Amount)
 U: 사용 시나리오(재생, 결정성, 배속, 히치) (Usage)
 O: 축 오프셋 (Offset)
 V: 입력 검증 (Validation)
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
    /// MotionTrack의 평가, 총 회전량, 입력 검증을 검증합니다.
    /// </summary>
    // ============================================================
    public sealed class TEST_MotionTrack
    {

    #region 헬퍼

        private static readonly Quaternion identity = new(0f, 0f, 0f, 1f);

        private static readonly float[] intervalStarts =
        {
            0.02f, 0.1f, 0.18f, -0.1f
        };

        private static readonly float[] intervalEnds =
        {
            0.11f, 0.27f, 0.3f, 0.05f
        };

        private static Vector3[] Positions(params Vector3[] values)
        {
            return values;
        }

        private static Quaternion[] Rotations(params Quaternion[] values)
        {
            return values;
        }

        private static float[] Floats(params float[] values)
        {
            return values;
        }

        // 여러 축이 섞인 방향 샘플 다섯 개.
        private static Quaternion[] MixedRotations()
        {
            return Rotations
            (
                identity,
                AxisAngle(new Vector3(1f, 0f, 0f), 0.9f),
                AxisAngle(new Vector3(1f, 2f, 0f), 1.7f),
                AxisAngle(new Vector3(0f, 1f, 3f), 2.4f),
                AxisAngle(new Vector3(-1f, 1f, 1f), 3.0f)
            );
        }

        // 샘플마다 같은 각도(도)씩 Up 둘레로 돌고 몸이 기울어 있는 방향 샘플.
        private static Quaternion[] TiltedYawRotations(int count, float totalDegrees, float tiltDegrees)
        {
            var rotations = new Quaternion[count];
            var tilt = AxisAngle(Vector3.right, tiltDegrees * Mathf.Deg2Rad);

            for (var index = 0; index < count; index++)
            {
                rotations[index] = AxisAngle(Vector3.up, totalDegrees * index / (count - 1) * Mathf.Deg2Rad) * tilt;
            }

            return rotations;
        }

        // Unity 네이티브 호출 없이 축과 각(라디안)으로 만든 회전.
        private static Quaternion AxisAngle(Vector3 axis, float radians)
        {
            axis = axis.normalized;

            var sin = Mathf.Sin(radians * 0.5f);

            return new Quaternion(axis.x * sin, axis.y * sin, axis.z * sin, Mathf.Cos(radians * 0.5f));
        }

        // 회전 벡터(축 × 라디안)를 회전으로 바꾼다.
        private static Quaternion Exp(Vector3 vector)
        {
            var angle = vector.magnitude;

            return angle < 1e-12f ? identity : AxisAngle(vector / angle, angle);
        }

        // 단위 회전을 짧은 쪽 회전 벡터(축 × 라디안)로 바꾼다.
        private static Vector3 Log(Quaternion rotation)
        {
            if (rotation.w < 0f)
            {
                rotation = Scale(rotation, -1f);
            }

            var vector = new Vector3(rotation.x, rotation.y, rotation.z);
            var sin = vector.magnitude;

            return sin < 1e-9f ? Vector3.zero : vector * (2f * Mathf.Atan2(sin, rotation.w) / sin);
        }

        private static Quaternion Conjugate(Quaternion rotation)
        {
            return new Quaternion(-rotation.x, -rotation.y, -rotation.z, rotation.w);
        }

        private static Quaternion Scale(Quaternion value, float factor)
        {
            return new Quaternion(value.x * factor, value.y * factor, value.z * factor, value.w * factor);
        }

        // 방향 샘플을 시간에 따라 짧은 쪽으로 구면 보간한 방향. Track과 별개로 정의대로 계산한다.
        private static Quaternion Orientation(Quaternion[] samples, float rate, float time)
        {
            var position = Mathf.Clamp(time * rate, 0f, samples.Length - 1);
            var index = Mathf.Min((int)position, samples.Length - 2);
            var weight = position - index;

            return Exp(Log(samples[index + 1] * Conjugate(samples[index])) * weight) * samples[index];
        }

        // 구간과 겹치는 샘플 칸마다 증분(짧은 쪽 로그)을 비율로 더한 총 회전량. Track과 별개로 정의대로 계산한다.
        private static void Accumulate(Quaternion[] samples, float rate, float from, float to, out float travel)
        {
            var a = Mathf.Clamp(from * rate, 0f, samples.Length - 1);
            var b = Mathf.Clamp(to * rate, 0f, samples.Length - 1);
            var low = Mathf.Min(a, b);
            var high = Mathf.Max(a, b);

            travel = 0f;

            for (var index = 0; index < samples.Length - 1; index++)
            {
                var overlap = Mathf.Max(0f, Mathf.Min(high, index + 1) - Mathf.Max(low, index));
                var step = Log(samples[index + 1] * Conjugate(samples[index]));

                travel += step.magnitude * overlap;
            }
        }

        // Vector3의 ==는 근삿값 비교라 성분을 정확히 비교한다.
        private static bool Same(Vector3 a, Vector3 b)
        {
            return a.x == b.x && a.y == b.y && a.z == b.z;
        }

        private static float Distance(Quaternion a, Quaternion b)
        {
            return 1f - Mathf.Abs(a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w);
        }

        private static void AssertVector(Vector3 expected, Vector3 actual, float tolerance = 1e-3f)
        {
            Assert.That((expected - actual).magnitude, Is.LessThan(tolerance * (1f + expected.magnitude)), $"expected {expected} but was {actual}");
        }

        // 평가한 자세 변화가 기대 자세와 같은지 본다(q와 -q는 같은 자세).
        private static void AssertPose(Quaternion actual, Quaternion expected, float tolerance = 1e-5f)
        {
            Assert.That(Distance(actual, expected), Is.LessThan(tolerance));
        }

    #endregion

    #region Y: Yaw

        // ----------------------------------------------------------------------
        /// <summary>
        /// Y축 회전만 있는 방향 샘플은 같은 데이터의 Yaw Track과 같은 결과를 냅니다.
        /// </summary>
        // ----------------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_Y축방향샘플은Yaw와같은결과()
        {
            var positions = Positions(Vector3.zero, new Vector3(0f, 0f, 1f), new Vector3(1f, 0f, 2f), new Vector3(2f, 1f, 2f));
            var yaws = Floats(0f, 30f, 100f, 60f);
            var rotations = new Quaternion[yaws.Length];

            for (var index = 0; index < yaws.Length; index++)
            {
                rotations[index] = AxisAngle(Vector3.up, yaws[index] * Mathf.Deg2Rad);
            }

            var yawTrack = MotionTrack.FromYaw(10f, positions, yaws);
            var rotationTrack = MotionTrack.FromRotations(10f, positions, rotations);
            var body = AxisAngle(new Vector3(1f, 2f, 3f), 0.9f);

            Assert.That(yawTrack.HasRotation, Is.True);
            Assert.That(rotationTrack.HasRotation, Is.True);

            for (var index = 0; index < intervalStarts.Length; index++)
            {
                var from = intervalStarts[index];
                var to = intervalEnds[index];

                yawTrack.EvaluateVelocity(from, to, 0.05f, body, out var yawLinear, out var yawAngular);
                rotationTrack.EvaluateVelocity(from, to, 0.05f, body, out var rotationLinear, out var rotationAngular);

                AssertVector(yawLinear, rotationLinear, 1e-5f);
                AssertVector(yawAngular, rotationAngular, 2e-3f);

                yawTrack.Evaluate(from, to, out var yawChange);
                rotationTrack.Evaluate(from, to, out var rotationChange);

                AssertVector(yawChange.Position, rotationChange.Position, 1e-6f);
                AssertPose(yawChange.Rotation, rotationChange.Rotation, 1e-6f);
                Assert.That(yawChange.Travel, Is.EqualTo(rotationChange.Travel).Within(1e-4f));
            }
        }

        // ------------------------------------------------------------
        /// <summary>
        /// <br/> Yaw Track은 샘플 한 칸 안에서 각도 제한이 없습니다.
        /// <br/> 한 칸에서 여러 바퀴 돌아도 누적 각도의 비율 그대로 나옵니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_Yaw는칸안에서여러바퀴도각도제한없음()
        {
            var yaws = Floats(0f, 400f, 1100f, 1500f);
            var track = MotionTrack.FromYaw(2f, new Vector3[4], yaws);

            // 첫 칸(0~0.5초)은 400도, 둘째 칸(0.5~1초)은 700도.
            track.Evaluate(0f, 0.5f, out var first);
            track.Evaluate(0.5f, 1f, out var second);

            AssertPose(first.Rotation, AxisAngle(Vector3.up, 400f * Mathf.Deg2Rad));
            AssertPose(second.Rotation, AxisAngle(Vector3.up, 700f * Mathf.Deg2Rad));
            Assert.That(first.Travel, Is.EqualTo(400f * Mathf.Deg2Rad).Within(1e-4f));
            Assert.That(second.Travel, Is.EqualTo(700f * Mathf.Deg2Rad).Within(1e-4f));

            // 칸의 0.2에서 0.4까지는 비율 0.2라 80도이고, 0.1초 동안이면 800도/초다(Tick 하나는 180도 미만).
            track.EvaluateVelocity(0.1f, 0.2f, 0.1f, identity, out _, out var angular);

            AssertVector(new Vector3(0f, 800f * Mathf.Deg2Rad, 0f), angular, 1e-5f);
        }

    #endregion

    #region R: 3축 회전

        // ------------------------------------------------------------
        /// <summary>
        /// X축(Pitch) 회전은 같은 축의 각속도로 나옵니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_Pitch회전의각속도()
        {
            var rotations = new Quaternion[11];

            for (var index = 0; index < rotations.Length; index++)
            {
                rotations[index] = AxisAngle(Vector3.right, index * 9f * Mathf.Deg2Rad);
            }

            var track = MotionTrack.FromRotations(10f, new Vector3[11], rotations);

            track.EvaluateVelocity(0f, 1f, 1f, identity, out _, out var full);
            AssertVector(new Vector3(Mathf.PI * 0.5f, 0f, 0f), full);

            track.EvaluateVelocity(0.3f, 0.6f, 0.1f, identity, out _, out var part);
            AssertVector(new Vector3(Mathf.PI * 0.5f * 3f, 0f, 0f), part);
        }

        // ------------------------------------------------------------
        /// <summary>
        /// 3축 복합 회전의 구간 변화를 이어 붙이면 전체 변화와 같은 자세입니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_구간회전을이으면전체회전()
        {
            var rotations = MixedRotations();
            var track = MotionTrack.FromRotations(4f, new Vector3[rotations.Length], rotations);
            var chain = identity;
            const int steps = 137;

            for (var index = 0; index < steps; index++)
            {
                var from = track.Length * index / steps;
                var to = track.Length * (index + 1) / steps;

                track.Evaluate(from, to, out var change);

                chain = change.Rotation * chain;
            }

            track.Evaluate(0f, track.Length, out var whole);

            var expected = rotations[4] * Conjugate(rotations[0]);

            Assert.That(Distance(chain, expected), Is.LessThan(1e-5f));
            AssertPose(whole.Rotation, expected);
        }

        // ------------------------------------------------------------
        /// <summary>
        /// 샘플 사이는 짧은 쪽으로 구면 보간하므로 가운데는 각이 절반입니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_샘플사이는구면보간()
        {
            var axis = new Vector3(0f, 1f, 1f);
            var track = MotionTrack.FromRotations(1f, new Vector3[2], Rotations(identity, AxisAngle(axis, 2f)));

            track.Evaluate(0f, 0.5f, out var half);

            AssertPose(half.Rotation, AxisAngle(axis, 1f));
            Assert.That(half.Travel, Is.EqualTo(1f).Within(1e-4f));
        }

        // ------------------------------------------------------------
        /// <summary>
        /// q와 -q는 같은 회전이고 크기가 1이 아닌 샘플은 정규화합니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_부호와크기에무관()
        {
            var first = AxisAngle(new Vector3(1f, 1f, 0f), 0.4f);
            var second = AxisAngle(new Vector3(1f, 1f, 0f), 1.1f);
            var third = AxisAngle(new Vector3(0f, 1f, 1f), 2.0f);
            var plain = MotionTrack.FromRotations(2f, new Vector3[3], Rotations(first, second, third));
            var flipped = MotionTrack.FromRotations(2f, new Vector3[3], Rotations(first, Scale(second, -1f), third));
            var scaled = MotionTrack.FromRotations(2f, new Vector3[3], Rotations(first, Scale(second, 3f), third));

            for (var time = 0f; time <= 1f; time += 0.07f)
            {
                plain.Evaluate(0f, time, out var expected);
                flipped.Evaluate(0f, time, out var flippedChange);
                scaled.Evaluate(0f, time, out var scaledChange);

                AssertPose(expected.Rotation, flippedChange.Rotation, 1e-6f);
                AssertPose(expected.Rotation, scaledChange.Rotation, 1e-6f);
                Assert.That(flippedChange.Travel, Is.EqualTo(expected.Travel).Within(1e-4f));
                Assert.That(scaledChange.Travel, Is.EqualTo(expected.Travel).Within(1e-4f));
            }
        }

        // ------------------------------------------------------------
        /// <summary>
        /// <br/> 시점은 [0, Length]로 제한하고 같은 시점은 변화가 없습니다.
        /// <br/> 시점이 거꾸로면 위치와 회전이 반대이고 회전 이동량은 같습니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_시점제한과제자리()
        {
            var positions = Positions(Vector3.zero, new Vector3(1f, 0f, 0f), new Vector3(1f, 2f, 0f));
            var track = MotionTrack.FromRotations(2f, positions, Rotations(identity, AxisAngle(Vector3.right, 1f), AxisAngle(Vector3.right, 2f)));

            track.Evaluate(0f, track.Length, out var whole);
            track.Evaluate(-5f, 100f, out var clamped);
            track.Evaluate(float.NegativeInfinity, float.PositiveInfinity, out var infinite);
            track.Evaluate(0.7f, 0.7f, out var still);
            track.Evaluate(0.3f, 0.9f, out var forward);
            track.Evaluate(0.9f, 0.3f, out var backward);

            AssertPose(whole.Rotation, clamped.Rotation, 1e-6f);
            AssertPose(whole.Rotation, infinite.Rotation, 1e-6f);
            Assert.That(clamped.Travel, Is.EqualTo(whole.Travel).Within(1e-6f));
            Assert.That(infinite.Travel, Is.EqualTo(whole.Travel).Within(1e-6f));
            AssertVector(whole.Position, new Vector3(1f, 2f, 0f), 1e-6f);
            AssertPose(still.Rotation, identity, 1e-12f);
            Assert.That(still.Travel, Is.EqualTo(0f));
            AssertPose(forward.Rotation, Conjugate(backward.Rotation), 1e-6f);
            AssertVector(forward.Position, -backward.Position, 1e-6f);
            Assert.That(forward.Travel, Is.EqualTo(backward.Travel).Within(1e-6f));
        }

        // ------------------------------------------------------------
        /// <summary>
        /// 샘플 경계에 놓인 같은 시점은 구간 길이가 없어 변화가 없습니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_샘플경계의같은시점은변화없음()
        {
            var positions = Positions(Vector3.zero, new Vector3(1f, 0f, 0f), new Vector3(1f, 2f, 0f));
            var track = MotionTrack.FromRotations(2f, positions, Rotations(identity, AxisAngle(Vector3.right, 1f), AxisAngle(Vector3.right, 2f)));
            var knots = Floats(0f, 0.5f, 1f);

            for (var index = 0; index < knots.Length; index++)
            {
                track.Evaluate(knots[index], knots[index], out var still);

                AssertPose(still.Rotation, identity, 1e-12f);
                Assert.That(still.Position, Is.EqualTo(Vector3.zero));
                Assert.That(still.Travel, Is.EqualTo(0f));
            }
        }

    #endregion

    #region B: 샘플 경계를 넘는 평가와 큰 회전

        // --------------------------------------------------------------------------------
        /// <summary>
        /// <br/> 샘플 경계를 넘는 구간의 3축 회전은 방향 샘플에서 정의대로 구한 변화와 같은 자세입니다.
        /// <br/> 누적 벡터의 차이가 아니라 부분 회전을 이어 합성하기 때문입니다.
        /// </summary>
        // --------------------------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_경계를넘는구간은정확한자세()
        {
            var rotations = MixedRotations();
            const float rate = 4f;

            var track = MotionTrack.FromRotations(rate, new Vector3[rotations.Length], rotations);
            var random = new System.Random(7);
            var crossed = 0;

            for (var trial = 0; trial < 300; trial++)
            {
                var from = (float)(random.NextDouble() * (track.Length + 0.2) - 0.1);
                var to = from + (float)(random.NextDouble() * 0.9 - 0.3);
                var expected = Orientation(rotations, rate, to) * Conjugate(Orientation(rotations, rate, from));

                track.Evaluate(from, to, out var change);

                AssertPose(change.Rotation, expected, 1e-6f);

                if (Mathf.Floor(Mathf.Clamp(from, 0f, track.Length) * rate) != Mathf.Floor(Mathf.Clamp(to, 0f, track.Length) * rate))
                {
                    crossed++;
                }
            }

            // 경계를 넘는 구간이 실제로 충분히 검증됐는지 확인한다.
            Assert.That(crossed, Is.GreaterThan(100));
        }

        // ----------------------------------------------------------------------
        /// <summary>
        /// <br/> 경계를 넘는 짧은 구간을 이어 붙이면 속도 평가가 전체 회전과 이어집니다.
        /// <br/> 매 Tick 각속도로 Body를 돌려도 Track 끝 방향에 닿는다는 뜻입니다.
        /// </summary>
        // ----------------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_Tick단위로이은회전이끝방향과같음()
        {
            var rotations = Rotations
            (
                identity,
                AxisAngle(new Vector3(1f, 0f, 0f), 1.2f),
                AxisAngle(new Vector3(1f, 2f, 0f), 2.4f),
                AxisAngle(new Vector3(0f, 1f, 3f), 3.6f),
                AxisAngle(new Vector3(-1f, 1f, 1f), 4.4f)
            );
            const float rate = 30f / 7f;

            var track = MotionTrack.FromRotations(rate, new Vector3[rotations.Length], rotations);
            var body = identity;
            var delta = 1f / 50f;
            var time = 0f;

            while (time + delta <= track.Length)
            {
                track.EvaluateVelocity(time, time + delta, delta, identity, out _, out var angular);

                body = Exp(angular * delta) * body;
                time += delta;
            }

            var expected = Orientation(rotations, rate, time) * Conjugate(rotations[0]);

            Assert.That(Distance(body, expected), Is.LessThan(2e-5f));
        }

        // --------------------------------------------------------------------------------
        /// <summary>
        /// <br/> 한 번의 평가에서 총 회전이 180도를 넘어도 구간을 나누지 않고 자세가 정확합니다.
        /// <br/> 회전한 양은 자세가 아니라 총 회전량이 정의대로 알려 줍니다.
        /// </summary>
        // --------------------------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_큰회전도나누지않고자세가정확하고양은따로나옴()
        {
            var mixed = Rotations(identity, AxisAngle(new Vector3(1f, 0f, 0f), 2.0f), AxisAngle(new Vector3(0f, 1f, 0f), 2.0f), AxisAngle(new Vector3(0f, 0f, 1f), 2.0f));
            var track = MotionTrack.FromRotations(1f, new Vector3[4], mixed);

            track.Evaluate(0f, 3f, out var whole);

            Accumulate(mixed, 1f, 0f, 3f, out var travel);

            Assert.That(travel, Is.GreaterThan(Mathf.PI));
            Assert.That(whole.Travel, Is.EqualTo(travel).Within(1e-4f));
            AssertPose(whole.Rotation, mixed[3] * Conjugate(mixed[0]));

            // 한 칸이 180도를 넘는 Yaw도 자세는 정확하고 양은 접히지 않는다.
            var yaw = MotionTrack.FromYaw(1f, new Vector3[3], Floats(0f, 500f, 1300f));

            yaw.Evaluate(0.25f, 1.75f, out var spin);

            var expected = (0.75f * 500f + 0.75f * 800f) * Mathf.Deg2Rad;

            AssertPose(spin.Rotation, AxisAngle(Vector3.up, expected));
            Assert.That(spin.Travel, Is.EqualTo(expected).Within(1e-4f));
        }

        // ------------------------------------------------------------
        /// <summary>
        /// <br/> 정확히 반 바퀴와 그 홀수 배, 한 바퀴에서도
        /// <br/> 자세와 총 회전량이 정확합니다.
        /// <br/> 한 칸 전체와 일부, 칸 경계에서 끝나는 구간을 확인합니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_반바퀴와홀수배에서도자세와양이정확()
        {
            var degrees = Floats(90f, 180f, 270f, 360f, 540f, 720f, 900f, -180f, -540f);

            for (var index = 0; index < degrees.Length; index++)
            {
                var track = MotionTrack.FromYaw(1f, new Vector3[3], Floats(0f, degrees[index], degrees[index] * 2f));
                var radians = degrees[index] * Mathf.Deg2Rad;

                // 첫 칸 전체, 둘째 칸 전체, 두 칸에 걸친 구간.
                var starts = Floats(0f, 1f, 0f, 0.5f);
                var ends = Floats(1f, 2f, 2f, 1.5f);
                var scales = Floats(1f, 1f, 2f, 1f);

                for (var trial = 0; trial < starts.Length; trial++)
                {
                    track.Evaluate(starts[trial], ends[trial], out var change);

                    var expected = radians * scales[trial];

                    AssertPose(change.Rotation, AxisAngle(Vector3.up, expected), 1e-5f);
                    Assert.That(change.Travel, Is.EqualTo(Mathf.Abs(expected)).Within(1e-4f), $"{degrees[index]} degrees, trial {trial}");
                }
            }
        }

        // ------------------------------------------------------------
        /// <summary>
        /// <br/> 한 Tick의 회전이 반 바퀴 이상이면 각속도의 크기만 접히고
        /// <br/> Body가 닿는 자세는 정확합니다. 180도는 방향을 정할 수 없어
        /// <br/> 크기만 맞고, 한 바퀴는 제자리라 0입니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_한Tick이반바퀴이상이면각속도만접히고자세는정확()
        {
            var degrees = Floats(120f, 180f, 240f, 360f, 540f, 720f);
            var delta = 0.5f;

            for (var index = 0; index < degrees.Length; index++)
            {
                var track = MotionTrack.FromYaw(1f, new Vector3[2], Floats(0f, degrees[index]));

                track.EvaluateVelocity(0f, 1f, delta, identity, out _, out var angular);

                var body = Exp(angular * delta);

                AssertPose(body, AxisAngle(Vector3.up, degrees[index] * Mathf.Deg2Rad), 1e-5f);
                Assert.That(angular.magnitude * delta, Is.LessThanOrEqualTo(Mathf.PI + 1e-4f), $"{degrees[index]} degrees");
            }

            // 180도는 같은 자세로 가는 두 방향이 모두 맞아 크기만 보장한다.
            var half = MotionTrack.FromYaw(1f, new Vector3[2], Floats(0f, 180f));

            half.EvaluateVelocity(0f, 1f, delta, identity, out _, out var halfAngular);

            Assert.That(halfAngular.magnitude * delta, Is.EqualTo(Mathf.PI).Within(1e-3f));
        }

    #endregion

    #region M: 총 회전량

        // ------------------------------------------------------------
        /// <summary>
        /// <br/> 한 축으로 여러 바퀴 돈 구간은 샘플 경계를 넘어도
        /// <br/> 총 회전량이 유지됩니다.
        /// <br/> 자세는 한 바퀴 단위가 접혀 항등입니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_회전량은한축여러바퀴를유지()
        {
            var yaws = Floats(0f, 360f, 720f, 1080f);
            var track = MotionTrack.FromYaw(1f, new Vector3[4], yaws);

            track.Evaluate(0.5f, 2.5f, out var measured);

            Assert.That(measured.Travel, Is.EqualTo(720f * Mathf.Deg2Rad).Within(1e-3f));
            Assert.That(Distance(measured.Rotation, identity), Is.LessThan(1e-5f));

            // 거꾸로 돌려도 총 회전량은 같다.
            track.Evaluate(2.5f, 0.5f, out var reversed);

            Assert.That(reversed.Travel, Is.EqualTo(measured.Travel).Within(1e-6));
        }

        // ------------------------------------------------------------
        /// <summary>
        /// <br/> 반 바퀴의 홀수 배도 바퀴 수를 잃지 않습니다.
        /// <br/> 자세는 반 바퀴에서 방향이 정해지지 않지만
        /// <br/> 양은 칸별로 더해 구하기 때문입니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_회전량은반바퀴의홀수배도바퀴수유지()
        {
            var degrees = Floats(180f, 540f, 900f, 1260f);
            var counts = Floats(8f, 10f, 16f, 64f);

            for (var d = 0; d < degrees.Length; d++)
            {
                for (var c = 0; c < counts.Length; c++)
                {
                    var count = (int)counts[c];
                    var yaws = new float[count];

                    for (var index = 0; index < count; index++)
                    {
                        yaws[index] = degrees[d] * index / (count - 1);
                    }

                    var track = MotionTrack.FromYaw(1f, new Vector3[count], yaws);
                    track.Evaluate(0f, count - 1, out var measured);
                    var radians = degrees[d] * Mathf.Deg2Rad;

                    Assert.That(measured.Travel, Is.EqualTo(radians).Within(1e-3));
                    Assert.That(Distance(measured.Rotation, AxisAngle(Vector3.up, radians)), Is.LessThan(1e-5f));
                }
            }
        }

        // ----------------------------------------------------------------------
        /// <summary>
        /// 샘플이 많고 누적 각도가 커서 float 오차가 쌓여도 한 축 여러 바퀴를 잃지 않습니다.
        /// </summary>
        // ----------------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_회전량은긴구간의여러바퀴를유지()
        {
            var counts = Floats(2000f, 500f, 5000f);
            var turns = Floats(36000f, 36000f, 129600f);

            for (var c = 0; c < counts.Length; c++)
            {
                var count = (int)counts[c];
                var degrees = turns[c];
                var yaws = new float[count];

                for (var index = 0; index < count; index++)
                {
                    yaws[index] = degrees * index / (count - 1);
                }

                var track = MotionTrack.FromYaw(30f, new Vector3[count], yaws);
                track.Evaluate(0f, track.Length, out var measured);
                var expected = degrees * Mathf.Deg2Rad;

                Assert.That(measured.Travel, Is.EqualTo(expected).Within(expected * 1e-4f), $"{count} samples");
                Assert.That(Distance(measured.Rotation, identity), Is.LessThan(1e-4f));
            }
        }

        // ------------------------------------------------------------
        /// <summary>
        /// <br/> 몸이 기울어 있어도 Up 둘레로 도는 바퀴 수가 유지됩니다.
        /// <br/> 기울기가 일정하면 총 회전량이 누적한 Yaw입니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_회전량은기울어진Yaw의바퀴수를유지()
        {
            var rotations = TiltedYawRotations(25, 720f, 20f);
            var track = MotionTrack.FromRotations(24f, new Vector3[rotations.Length], rotations);

            track.Evaluate(0f, track.Length, out var measured);

            Assert.That(measured.Travel, Is.EqualTo(720f * Mathf.Deg2Rad).Within(2e-3));
            Assert.That(Distance(measured.Rotation, rotations[24] * Conjugate(rotations[0])), Is.LessThan(1e-5f));
        }

        // ------------------------------------------------------------
        /// <summary>
        /// <br/> 3축 회전의 평가는 정의대로 더한 총 회전량,
        /// <br/> 구면 보간한 자세 변화와 같습니다.
        /// <br/> 시점이 거꾸로면 자세 변화가 반대입니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_회전량은정의대로더한값과같음()
        {
            var rotations = MixedRotations();
            const float rate = 4f;

            var positions = Positions(Vector3.zero, new Vector3(1f, 0f, 0f), new Vector3(1f, 2f, 0f), new Vector3(0f, 2f, 3f), new Vector3(0f, 0f, 3f));
            var track = MotionTrack.FromRotations(rate, positions, rotations);
            var random = new System.Random(11);

            for (var trial = 0; trial < 200; trial++)
            {
                var from = (float)(random.NextDouble() * (track.Length + 0.2) - 0.1);
                var to = (float)(random.NextDouble() * (track.Length + 0.2) - 0.1);

                Accumulate(rotations, rate, from, to, out var travel);

                track.Evaluate(from, to, out var measured);
                var expected = Orientation(rotations, rate, to) * Conjugate(Orientation(rotations, rate, from));

                Assert.That(measured.Travel, Is.EqualTo(travel).Within(1e-3 * (1.0 + travel)), $"from {from} to {to}");
                Assert.That(Distance(measured.Rotation, expected), Is.LessThan(1e-5f), $"from {from} to {to}");
            }

            // 위치 변위는 시점의 위치 차이다.
            track.Evaluate(0.25f, 0.75f, out var span);

            AssertVector(new Vector3(0f, 2f, 3f) - new Vector3(1f, 0f, 0f), span.Position, 1e-5f);
        }

    #endregion

    #region U: 사용 시나리오

        // ----------------------------------------------------------------------
        /// <summary>
        /// <br/> 앵커(재생 시작 방향)를 고정하면 저작한 경로가 그대로 재생됩니다.
        /// <br/> 매 Tick 현재 방향을 넘기면 돌아가는 Track에서 경로가 굽습니다.
        /// </summary>
        // ----------------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_앵커를고정하면저작한경로가재생됨()
        {
            // 1초 동안 앞으로 1m 가면서 90도 도는 Track.
            var positions = new Vector3[11];
            var yaws = new float[11];

            for (var index = 0; index < positions.Length; index++)
            {
                positions[index] = new Vector3(0f, 0f, index * 0.1f);
                yaws[index] = index * 9f;
            }

            var track = MotionTrack.FromYaw(10f, positions, yaws);
            var anchor = AxisAngle(Vector3.up, Mathf.PI * 0.5f);   // 재생을 시작할 때 Body는 +X를 본다.
            var delta = 0.02f;
            var fixedPosition = Vector3.zero;
            var chasingPosition = Vector3.zero;
            var body = anchor;
            var time = 0f;

            while (time + delta <= track.Length + 1e-4f)
            {
                track.EvaluateVelocity(time, time + delta, delta, anchor, out var fixedLinear, out var fixedAngular);
                track.EvaluateVelocity(time, time + delta, delta, body, out var chasingLinear, out _);

                fixedPosition += fixedLinear * delta;
                chasingPosition += chasingLinear * delta;
                body = Exp(fixedAngular * delta) * body;
                time += delta;
            }

            // 앵커를 고정하면 Track의 변위가 앵커로 월드에 놓인 그대로이고 자세는 앵커 위에 Track의 회전이 쌓인다.
            AssertVector(new Vector3(time, 0f, 0f), fixedPosition, 1e-3f);
            Assert.That(Distance(body, AxisAngle(Vector3.up, Mathf.PI * 0.5f + time * Mathf.PI * 0.5f)), Is.LessThan(1e-4f));

            // 현재 방향을 넘기면 이미 돈 만큼 한 번 더 돌아 경로가 굽는다.
            Assert.That((chasingPosition - fixedPosition).magnitude, Is.GreaterThan(0.5f));
        }

        // --------------------------------------------------------------------------------
        /// <summary>
        /// <br/> 같은 데이터와 같은 시각이면 같은 값이 나오고 이전 평가에 영향을 받지 않습니다.
        /// <br/> 서버와 클라이언트가 재생 시각과 배속만 주고받아도 같은 속도를 얻는다는 뜻입니다.
        /// </summary>
        // --------------------------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_같은입력은평가순서와상관없이같은값()
        {
            var rotations = MixedRotations();
            var positions = Positions(Vector3.zero, new Vector3(1f, 0f, 0f), new Vector3(1f, 2f, 0f), new Vector3(0f, 2f, 3f), new Vector3(0f, 0f, 3f));
            var server = MotionTrack.FromRotations(4f, positions, rotations);
            var client = MotionTrack.FromRotations(4f, positions, rotations);
            var anchor = AxisAngle(new Vector3(1f, 2f, 3f), 0.7f);
            var random = new System.Random(21);
            var froms = new float[40];
            var tos = new float[40];
            var first = new Vector3[80];

            for (var index = 0; index < froms.Length; index++)
            {
                froms[index] = (float)(random.NextDouble() * server.Length);
                tos[index] = Mathf.Min(server.Length, froms[index] + (float)(random.NextDouble() * 0.05));

                server.EvaluateVelocity(froms[index], tos[index], 0.02f, anchor, out first[index * 2], out first[index * 2 + 1]);
            }

            // 클라이언트는 거꾸로 순서로 평가하고 서버는 다시 평가해도 같다.
            for (var index = froms.Length - 1; index >= 0; index--)
            {
                client.EvaluateVelocity(froms[index], tos[index], 0.02f, anchor, out var linear, out var angular);

                Assert.That(Same(linear, first[index * 2]), Is.True, $"case {index} linear");
                Assert.That(Same(angular, first[index * 2 + 1]), Is.True, $"case {index} angular");

                server.EvaluateVelocity(froms[index], tos[index], 0.02f, anchor, out linear, out angular);

                Assert.That(Same(linear, first[index * 2]), Is.True, $"case {index} repeat linear");
                Assert.That(Same(angular, first[index * 2 + 1]), Is.True, $"case {index} repeat angular");
            }
        }

        // ------------------------------------------------------------
        /// <summary>
        /// 배속이 달라도 같은 Track 끝 방향에 닿고 Tick 수만 달라집니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_배속이달라도끝방향이같음()
        {
            var rotations = MixedRotations();
            const float rate = 4f;

            var track = MotionTrack.FromRotations(rate, new Vector3[rotations.Length], rotations);
            var delta = 0.02f;
            var ticks = new int[2];
            var speeds = Floats(1f, 3f);

            for (var index = 0; index < speeds.Length; index++)
            {
                var body = identity;
                var time = 0f;

                while (time + delta * speeds[index] <= track.Length)
                {
                    track.EvaluateVelocity(time, time + delta * speeds[index], delta, identity, out _, out var angular);

                    body = Exp(angular * delta) * body;
                    time += delta * speeds[index];
                    ticks[index]++;
                }

                var expected = Orientation(rotations, rate, time) * Conjugate(rotations[0]);

                Assert.That(Distance(body, expected), Is.LessThan(5e-5f), $"speed {speeds[index]}");
            }

            Assert.That(ticks[0], Is.GreaterThan(ticks[1] * 2));
        }

        // ------------------------------------------------------------
        /// <summary>
        /// <br/> 프레임 히치로 한 Tick의 회전이 180도를 넘어도
        /// <br/> 자세는 정확하지만 각속도는 맞지 않습니다.
        /// <br/> Tick 루프가 시간을 나눠 따라잡으면 속도까지 정확합니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_히치는Tick을나눠서따라잡음()
        {
            // 초당 720도 도는 Track.
            var yaws = new float[11];

            for (var index = 0; index < yaws.Length; index++)
            {
                yaws[index] = index * 72f;
            }

            var track = MotionTrack.FromYaw(10f, new Vector3[11], yaws);
            var speed = 720f * Mathf.Deg2Rad;

            // 0.5초가 한 번에 오면 자세는 정확하지만(한 바퀴는 제자리) 각속도는 360도가 접혀 맞지 않는다.
            track.EvaluateVelocity(0f, 0.5f, 0.5f, identity, out _, out var hitch);

            Assert.That(Distance(Exp(hitch * 0.5f), AxisAngle(Vector3.up, Mathf.PI * 2f)), Is.LessThan(1e-4f));
            Assert.That(hitch.magnitude, Is.LessThan(speed * 0.1f));

            // Tick으로 나눠서 따라잡으면 Tick마다 각속도가 맞고 자세도 정확하다.
            var body = identity;
            var tick = 0.02f;

            for (var index = 0; index < 25; index++)
            {
                track.EvaluateVelocity(index * tick, (index + 1) * tick, tick, identity, out _, out var angular);

                Assert.That(angular.y, Is.EqualTo(speed).Within(speed * 1e-3f));

                body = Exp(angular * tick) * body;
            }

            Assert.That(Distance(body, AxisAngle(Vector3.up, Mathf.PI * 2f)), Is.LessThan(1e-4f));
        }

        // --------------------------------------------------------------------------------
        /// <summary>
        /// <br/> Tick마다 평가한 총 회전량을 더하면
        /// <br/> 같은 구간을 한 번에 평가한 값과 같습니다.
        /// <br/> 한 방향으로 도는 Yaw는 Tick마다의 회전 벡터 합이 Up 둘레의 총 회전량과 같습니다.
        /// </summary>
        // --------------------------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_Tick을더하면한번에평가한값과같음()
        {
            var rotations = MixedRotations();
            const float rate = 4f;

            var mixed = MotionTrack.FromRotations(rate, new Vector3[rotations.Length], rotations);
            var yaw = MotionTrack.FromYaw(10f, new Vector3[11], Floats(0f, 40f, 80f, 120f, 160f, 200f, 240f, 280f, 320f, 360f, 400f));
            var tracks = new MotionTrack[2];
            var delta = 0.02f;

            tracks[0] = mixed;
            tracks[1] = yaw;

            for (var t = 0; t < tracks.Length; t++)
            {
                var track = tracks[t];
                var travel = 0.0;
                var vectors = Vector3.zero;
                var count = (int)(track.Length / delta);

                for (var index = 0; index < count; index++)
                {
                    track.Evaluate(index * delta, (index + 1) * delta, out var change);

                    travel += change.Travel;
                    vectors += Log(change.Rotation);
                }

                track.Evaluate(0f, count * delta, out var measured);

                Assert.That(measured.Travel, Is.EqualTo(travel).Within(1e-3 * (1.0 + travel)));

                if (t == 1)
                {
                    AssertVector(new Vector3(0f, measured.Travel, 0f), vectors, 1e-4f);
                }
            }
        }

    #endregion

    #region O: 축 오프셋

        // ----------------------------------------------------------------------
        /// <summary>
        /// anchor에 오프셋 회전을 곱하면 선속도와 각속도가 그 축 규칙으로 나옵니다.
        /// </summary>
        // ----------------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_오프셋회전으로축규칙변경()
        {
            // 위(+Y)가 +Z로, 앞(+Z)이 -Y로 가는 회전.
            var offset = AxisAngle(Vector3.right, Mathf.PI * 0.5f);
            var yawTrack = MotionTrack.FromYaw(1f, Positions(Vector3.zero, new Vector3(0f, 0f, 1f)), Floats(0f, 90f));

            yawTrack.EvaluateVelocity(0f, 1f, 1f, offset, out var linear, out var angular);

            AssertVector(new Vector3(0f, -1f, 0f), linear, 1e-4f);
            AssertVector(new Vector3(0f, 0f, Mathf.PI * 0.5f), angular, 1e-4f);

            var turned = Rotations(identity, AxisAngle(Vector3.right, Mathf.PI * 0.5f));
            var rotationTrack = MotionTrack.FromRotations(1f, Positions(Vector3.zero, Vector3.zero), turned);

            rotationTrack.EvaluateVelocity(0f, 1f, 1f, AxisAngle(Vector3.forward, Mathf.PI * 0.5f), out _, out var result);
            AssertVector(new Vector3(0f, Mathf.PI * 0.5f, 0f), result, 1e-3f);

            // 회전 벡터를 직접 담으면 어떤 축이든 Yaw 규칙(+Y)에 매이지 않는다. 2D 위에서 보기는 Z축 회전을 담는다.
            var planar = new MotionTrack(1f, Positions(Vector3.zero, new Vector3(1f, 0f, 0f)), Positions(Vector3.zero, new Vector3(0f, 0f, Mathf.PI * 0.5f)));

            planar.EvaluateVelocity(0f, 1f, 1f, identity, out var planarLinear, out var planarAngular);

            AssertVector(new Vector3(1f, 0f, 0f), planarLinear, 1e-5f);
            AssertVector(new Vector3(0f, 0f, Mathf.PI * 0.5f), planarAngular, 1e-5f);
        }

    #endregion

    #region V: 입력 검증

        // ------------------------------------------------------------
        /// <summary>
        /// 샘플 수 불일치와 영·비유한 값은 만들 때 거절합니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_생성입력검증()
        {
            var two = new Vector3[2];
            var broken = Positions(Vector3.zero, new Vector3(float.NaN, 0f, 0f));

            Assert.Throws<ArgumentException>(() => MotionTrack.FromRotations(1f, two, Rotations(identity)));
            Assert.Throws<ArgumentException>(() => MotionTrack.FromRotations(1f, two, Rotations(identity, Scale(identity, 0f))));
            Assert.Throws<ArgumentException>(() => MotionTrack.FromRotations(1f, two, Rotations(identity, new Quaternion(float.NaN, 0f, 0f, 1f))));
            Assert.Throws<ArgumentException>(() => MotionTrack.FromRotations(1f, broken, Rotations(identity, identity)));
            Assert.Throws<ArgumentException>(() => MotionTrack.FromRotations(1f, new Vector3[1], Rotations(identity)));
            Assert.Throws<ArgumentOutOfRangeException>(() => MotionTrack.FromRotations(0f, two, Rotations(identity, identity)));
            Assert.Throws<ArgumentException>(() => MotionTrack.FromYaw(1f, two, Floats(0f)));
            Assert.Throws<ArgumentOutOfRangeException>(() => MotionTrack.FromYaw(float.NaN, two, Floats(0f, 1f)));

            // 비유한 Yaw는 Yaw 인자의 오류로 알린다.
            var infinite = Assert.Throws<ArgumentException>(() => MotionTrack.FromYaw(1f, two, Floats(0f, float.PositiveInfinity)));
            var notNumber = Assert.Throws<ArgumentException>(() => MotionTrack.FromYaw(1f, two, Floats(0f, float.NaN)));

            Assert.That(infinite.ParamName, Is.EqualTo("yawDegrees"));
            Assert.That(notNumber.ParamName, Is.EqualTo("yawDegrees"));

            // 직접 담는 회전 벡터도 같은 검사를 한다.
            Assert.Throws<ArgumentException>(() => new MotionTrack(1f, two, Positions(Vector3.zero)));
            Assert.Throws<ArgumentException>(() => new MotionTrack(1f, two, Positions(Vector3.zero, new Vector3(0f, float.PositiveInfinity, 0f))));
            Assert.Throws<ArgumentException>(() => new MotionTrack(1f, broken));
            Assert.Throws<ArgumentException>(() => new MotionTrack(1f, new Vector3[1]));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MotionTrack(-1f, two));

            // 회전을 생략하면 회전 변화가 없다.
            var plain = new MotionTrack(1f, two);

            plain.Evaluate(0f, 1f, out var change);

            Assert.That(plain.HasRotation, Is.False);
            AssertPose(change.Rotation, identity, 1e-12f);
            Assert.That(change.Travel, Is.EqualTo(0f));
        }

        // ------------------------------------------------------------
        /// <summary>
        /// <br/> NaN 시점과 영·비유한 anchor는 거절하고,
        /// <br/> 크기가 1이 아닌 anchor는 정규화합니다.
        /// </summary>
        // ------------------------------------------------------------
        [Test]
        public void TEST_MotionTrack_평가입력검증()
        {
            var positions = Positions(Vector3.zero, Vector3.forward, new Vector3(0f, 0f, 3f));
            var yawTrack = MotionTrack.FromYaw(2f, positions, Floats(0f, 30f, 90f));
            var turned = Rotations(identity, AxisAngle(Vector3.up, 0.5f), AxisAngle(Vector3.up, 1.5f));
            var rotationTrack = MotionTrack.FromRotations(2f, positions, turned);
            var plainTrack = new MotionTrack(2f, positions);
            var tracks = new MotionTrack[3];

            tracks[0] = yawTrack;
            tracks[1] = rotationTrack;
            tracks[2] = plainTrack;

            for (var index = 0; index < tracks.Length; index++)
            {
                var track = tracks[index];

                Assert.Throws<ArgumentOutOfRangeException>(() => track.Evaluate(float.NaN, 0.5f, out _));
                Assert.Throws<ArgumentOutOfRangeException>(() => track.Evaluate(0f, float.NaN, out _));
                Assert.Throws<ArgumentOutOfRangeException>(() => track.EvaluateVelocity(float.NaN, 0f, 0.02f, identity, out _, out _));
                Assert.Throws<ArgumentOutOfRangeException>(() => track.EvaluateVelocity(0f, 0.5f, 0.02f, Scale(identity, 0f), out _, out _));
                Assert.Throws<ArgumentOutOfRangeException>(() => track.EvaluateVelocity(0f, 0.5f, 0.02f, new Quaternion(float.NaN, 0f, 0f, 1f), out _, out _));
                Assert.Throws<ArgumentOutOfRangeException>(() => track.EvaluateVelocity(0f, 0.5f, 0f, identity, out _, out _));

                var body = AxisAngle(new Vector3(1f, 2f, 3f), 0.8f);

                track.EvaluateVelocity(0.1f, 0.7f, 0.1f, body, out var unitLinear, out var unitAngular);
                track.EvaluateVelocity(0.1f, 0.7f, 0.1f, Scale(body, 4f), out var scaledLinear, out var scaledAngular);

                AssertVector(unitLinear, scaledLinear, 1e-5f);
                AssertVector(unitAngular, scaledAngular, 1e-4f);
            }
        }

    #endregion

    }
}
