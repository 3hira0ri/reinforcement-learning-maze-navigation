using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using System.Runtime.CompilerServices;
public class MoveToGoalAgent : Agent
{
    public override void OnEpisodeBegin()
    {
        transform.localPosition = new Vector3(0, 0.5f, 9.21000004f);
    }
    [SerializeField] private Transform targetTransform;
    [SerializeField] private Material winMaterial;
    [SerializeField] Material loseMaterial;
    [SerializeField] MeshRenderer floorMeshRenderer;
/*    public override void CollectObservations(VectorSensor sensor)
    {
        
        sensor.AddObservation(transform.localPosition);
        sensor.AddObservation(targetTransform.localPosition);
    }*/
    public override void Heuristic(in ActionBuffers actionsOut)
    {
        ActionSegment<float> continousActions = actionsOut.ContinuousActions;
        continousActions[0] = Input.GetAxisRaw("Horizontal");
        continousActions[1] = Input.GetAxisRaw("Vertical");
    }
    public override void OnActionReceived(ActionBuffers actions)
    {
        AddReward(-0.01f);
        float moveX = actions.ContinuousActions[0];
        float moveZ = actions.ContinuousActions[1];

        float moveSpeed = 2f;
        transform.localPosition += new Vector3(moveX, 0, moveZ) * Time.deltaTime * moveSpeed;
    }
    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Finish")){
            SetReward(+20f);
            floorMeshRenderer.material = winMaterial;
            EndEpisode();
        }
        if (other.CompareTag("wall"))
        {
            SetReward(-2f);
            floorMeshRenderer.material = loseMaterial;
            EndEpisode();
        }
    }
}
