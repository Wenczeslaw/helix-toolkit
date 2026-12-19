using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Labs.Input;
using HelixToolkit.SharpDX;
using HelixToolkit.SharpDX.Model.Scene;
using System.Diagnostics;

namespace HelixToolkit.Avalonia.SharpDX;

/// <summary>
/// An abstract base class for the mouse gesture handlers.
/// </summary>
internal abstract class MouseGestureHandler
{
    /// <summary>
    /// Initializes a new instance of the <see cref="MouseGestureHandler"/> class.
    /// </summary>
    /// <param name="controller">
    /// The camera controller.
    /// </param>
    protected MouseGestureHandler(CameraController controller)
    {
        Controller = controller;
    }

    /// <summary>
    /// Gets the origin.
    /// </summary>
    public Vector3 Origin
    {
        get
        {
            if (this.MouseDownNearestPoint3D != null)
            {
                return this.MouseDownNearestPoint3D.Value;
            }

            if (this.MouseDownPoint3D != null)
            {
                return this.MouseDownPoint3D.Value;
            }

            return new Vector3();
        }
    }

    /// <summary>
    /// Gets the camera.
    /// </summary>
    /// <value>The camera.</value>
    protected Camera? Camera
    {
        get
        {
            return this.Controller.ActualCamera;
        }
    }

    /// <summary>
    /// Gets the camera mode.
    /// </summary>
    /// <value>The camera mode.</value>
    protected CameraMode CameraMode
    {
        get
        {
            return this.Controller.CameraMode;
        }
    }

    /// <summary>
    /// Gets or sets the last point (in 2D screen coordinates).
    /// </summary>
    protected Point LastPoint
    {
        get; set;
    }

    /// <summary>
    /// Gets or sets the last point (in 3D world coordinates).
    /// </summary>
    protected Vector3? LastPoint3D
    {
        get; set;
    }
    /// <summary>
    /// Use to invert the left handed system
    /// </summary>
    /// <value>
    /// The inv.
    /// </value>
    protected int Inv { private set; get; } = 1;

    /// <summary>
    /// Gets the model up direction.
    /// </summary>
    /// <value>The model up direction.</value>
    protected Vector3 ModelUpDirection
    {
        get
        {
            return this.Controller.ModelUpDirection;
        }
    }

    /// <summary>
    /// Gets or sets the mouse down point at the nearest hit element (3D world coordinates).
    /// </summary>
    protected Vector3? MouseDownNearestPoint3D
    {
        get; set;
    }
    /// <summary>
    /// Gets or sets the mouse down nearest hit model bounding box center.
    /// </summary>
    /// <value>
    /// The mouse down nearest model bound center.
    /// </value>
    protected Vector3? MouseDownNearestModelBoundCenter
    {
        set; get;
    }

    /// <summary>
    /// Gets or sets the mouse down point (2D screen coordinates).
    /// </summary>
    protected Point MouseDownPoint
    {
        get; set;
    }

    /// <summary>
    /// Gets or sets the mouse down point (3D world coordinates).
    /// </summary>
    protected Vector3? MouseDownPoint3D
    {
        get; set;
    }

    /// <summary>
    /// Gets the rotation sensitivity.
    /// </summary>
    /// <value>The rotation sensitivity.</value>
    protected double RotationSensitivity
    {
        get
        {
            return this.Controller.RotationSensitivity;
        }
    }

    /// <summary>
    /// Gets the viewport.
    /// </summary>
    /// <value>The viewport.</value>
    public Viewport3DX Viewport
    {
        get
        {
            return Controller.Viewport;
        }
    }

    public CameraController Controller
    {
        get; private set;
    }

    /// <summary>
    /// Gets the zoom sensitivity.
    /// </summary>
    /// <value>The zoom sensitivity.</value>
    protected double ZoomSensitivity
    {
        get
        {
            return this.Controller.ZoomSensitivity;
        }
    }

    public bool IsActive { private set; get; } = false;

    protected List<HitTestResult> hits = new();

    /// <summary>
    /// Occurs when the manipulation is completed.
    /// </summary>
    /// <param name="e">
    /// The <see cref="Point"/> instance containing the event data.
    /// </param>
    public virtual void Completed(Point e)
    {
        var elapsed = (double)(Stopwatch.GetTimestamp() - startTick) / Stopwatch.Frequency * 1000; //this.ManipulationWatch.ElapsedMilliseconds;
        if (elapsed > 0 && elapsed < this.Controller.SpinReleaseTime)
        {
            this.OnInertiaStarting(elapsed);
        }
        startTick = Stopwatch.GetTimestamp();
        IsActive = false;
    }

    /// <summary>
    /// Occurs when the position is changed during a manipulation.
    /// </summary>
    /// <param name="e">
    /// The <see cref="Point"/> instance containing the event data.
    /// </param>
    public virtual void Delta(Point e)
    {
    }

    private bool isSubscribed;
    private MouseButton activeButton = MouseButton.None;
    private IPointer? activePointer;

    /// <summary>
    /// Executes the mouse gesture command.
    /// </summary>
    /// <param name="sender">
    /// The sender.
    /// </param>
    /// <param name="e">
    /// The event arguments.
    /// </param>
    public void Execute(object? sender, ExecutedRoutedEventArgs e)
    {
        if (!this.CanExecute())
        {
            return;
        }

        if (e.Parameter is not PointerEventArgs p)
        {
            return;
        }

        if (this.isSubscribed)
        {
            this.FinishGesture(this.activePointer, this.LastPoint, triggerInertia: false);
        }

        this.activeButton = GetPressedMouseButton(p, this.Viewport);
        this.activePointer = p.Pointer;
        this.AttachEventHandlers();
        this.Viewport.Focus();
        p.Pointer.Capture(this.Viewport);
        this.OnMouseDown(sender, p);
    }

    private void AttachEventHandlers()
    {
        if (this.isSubscribed)
        {
            return;
        }

        this.Viewport.PointerMoved += this.OnMouseMove;
        this.Viewport.AddHandler(InputElement.PointerReleasedEvent, this.OnMouseUp, RoutingStrategies.Bubble, handledEventsToo: true);
        this.Viewport.PointerCaptureLost += this.OnPointerCaptureLost;
        this.isSubscribed = true;
    }

    private void DetachEventHandlers()
    {
        if (!this.isSubscribed)
        {
            return;
        }

        this.Viewport.PointerMoved -= this.OnMouseMove;
        this.Viewport.RemoveHandler(InputElement.PointerReleasedEvent, this.OnMouseUp);
        this.Viewport.PointerCaptureLost -= this.OnPointerCaptureLost;
        this.isSubscribed = false;
    }

    private static MouseButton GetPressedMouseButton(PointerEventArgs e, Visual relativeTo)
    {
        return e.GetCurrentPoint(relativeTo).Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed => MouseButton.Left,
            PointerUpdateKind.MiddleButtonPressed => MouseButton.Middle,
            PointerUpdateKind.RightButtonPressed => MouseButton.Right,
            PointerUpdateKind.XButton1Pressed => MouseButton.XButton1,
            PointerUpdateKind.XButton2Pressed => MouseButton.XButton2,
            _ => MouseButton.None,
        };
    }

    private long startTick;
    /// <summary>
    /// Occurs when the manipulation is started.
    /// </summary>
    /// <param name="e">
    /// The <see cref="Point"/> instance containing the event data.
    /// </param>
    public virtual void Started(Point e)
    {
        this.SetMouseDownPoint(e);
        this.LastPoint = this.MouseDownPoint;
        this.LastPoint3D = this.MouseDownPoint3D;
        //this.ManipulationWatch.Restart();
        startTick = Stopwatch.GetTimestamp();
        Inv = Camera is not null && Camera.CreateLeftHandSystem ? -1 : 1;
        Controller.StopAnimations();
        Controller.PushCameraSetting();
        IsActive = true;
    }

    /// <summary>
    /// Un-projects a point from the screen (2D) to a point on plane (3D)
    /// </summary>
    /// <param name="p">
    /// The 2D point.
    /// </param>
    /// <param name="position">
    /// plane position
    /// </param>
    /// <param name="normal">
    /// plane normal
    /// </param>
    /// <returns>
    /// A 3D point.
    /// </returns>
    public Vector3? UnProject(Point p, Vector3 position, Vector3 normal)
    {
        var ray = this.GetRay(p);
        if (ray is null)
        {
            return null;
        }
        var plane = PlaneHelper.Create(position, normal);
        if (ray.Value.Intersects(ref plane, out Vector3 point))
        {
            return point;
        }
        else
        {
            return null;
        }
        //return ray.PlaneIntersection(position, normal);
    }

    /// <summary>
    /// Un-projects a point from the screen (2D) to a point on the plane trough the camera target point.
    /// </summary>
    /// <param name="p">
    /// The 2D point.
    /// </param>
    /// <returns>
    /// A 3D point.
    /// </returns>
    public Vector3? UnProject(Point p)
    {
        if (this.Camera is null)
        {
            return null;
        }

        return this.UnProject(p, this.Camera.CameraInternal.Target, this.Camera.CameraInternal.LookDirection);
    }

    /// <summary>
    /// Occurs when the command associated with this handler initiates a check to determine whether the command can be executed on the command target.
    /// </summary>
    /// <returns>
    /// True if the execution can continue.
    /// </returns>
    protected virtual bool CanExecute()
    {
        return true;
    }

    /// <summary>
    /// Gets the cursor for the gesture.
    /// </summary>
    /// <returns>
    /// A cursor.
    /// </returns>
    protected abstract Cursor GetCursor();

    /// <summary>
    /// Get the ray into the view volume given by the position in 2D (screen coordinates)
    /// </summary>
    /// <param name="position">
    /// A 2D point.
    /// </param>
    /// <returns>
    /// A ray
    /// </returns>
    protected Ray? GetRay(Point position)
    {
        return this.Viewport.UnProject(position.ToVector2());
    }

    /// <summary>
    /// Called when inertia is starting.
    /// </summary>
    /// <param name="elapsedTime">
    /// The elapsed time (milliseconds).
    /// </param>
    protected virtual void OnInertiaStarting(double elapsedTime)
    {
    }

    /// <summary>
    /// Called when the mouse button is pressed down.
    /// </summary>
    /// <param name="sender">
    /// The sender.
    /// </param>
    /// <param name="e">
    /// The <see cref="PointerEventArgs"/> instance containing the event data.
    /// </param>
    protected virtual void OnMouseDown(object? sender, PointerEventArgs? e)
    {
        if (e is not null)
        {
            this.Started(e.GetPosition(this.Viewport));
        }

        Controller.CursorHistory.Push(this.Viewport.Cursor);
        this.Viewport.Cursor = this.GetCursor();
    }

    /// <summary>
    /// The on mouse move.
    /// </summary>
    /// <param name="sender">
    /// The sender.
    /// </param>
    /// <param name="e">
    /// The event arguments.
    /// </param>
    protected virtual void OnMouseMove(object? sender, PointerEventArgs e)
    {
        if (e.Handled)
            return;
        this.Delta(e.GetPosition(this.Viewport));
    }

    /// <summary>
    /// The on mouse up.
    /// </summary>
    /// <param name="sender">
    /// The sender.
    /// </param>
    /// <param name="e">
    /// The event arguments.
    /// </param>
    protected virtual void OnMouseUp(object? sender, PointerReleasedEventArgs e)
    {
        if (this.activeButton != MouseButton.None && e.InitialPressMouseButton != this.activeButton)
        {
            return;
        }

        this.FinishGesture(e.Pointer, e.GetPosition(this.Viewport), triggerInertia: true);
    }

    private void OnPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (this.activePointer is not null && !ReferenceEquals(e.Pointer, this.activePointer))
        {
            return;
        }

        this.FinishGesture(pointer: null, this.LastPoint, triggerInertia: false);
    }

    private void FinishGesture(IPointer? pointer, Point position, bool triggerInertia)
    {
        this.DetachEventHandlers();
        this.activeButton = MouseButton.None;
        this.activePointer = null;

        if (pointer is not null && ReferenceEquals(pointer.Captured, this.Viewport))
        {
            pointer.Capture(null);
        }

        this.Viewport.Cursor = Controller.CursorHistory.Count > 0 ? Controller.CursorHistory.Pop() : new Cursor(StandardCursorType.Arrow);

        if (triggerInertia)
        {
            this.Completed(position);
        }
        else if (this.IsActive)
        {
            this.IsActive = false;
            this.Viewport.HideTargetAdorner();
            this.Viewport.HideZoomRectangle();
        }

        CheckCursorHistory();
    }

    private void CheckCursorHistory()
    {
        if (Controller.CursorHistory.Count == 0)
        {
            return;
        }
        foreach (var handler in Controller.MouseHandlers)
        {
            if (handler.IsActive)
            {
                return;
            }
        }
        Cursor? cur = null;
        while (Controller.CursorHistory.Count > 0)
        {
            cur = Controller.CursorHistory.Pop();
        }
        this.Viewport.Cursor = cur;
    }

    /// <summary>
    /// Calculate the screen position of a 3D point.
    /// </summary>
    /// <param name="p">
    /// The 3D point.
    /// </param>
    /// <returns>
    /// The 2D point.
    /// </returns>
    protected Point Project(Vector3 p)
    {
        return this.Viewport.Project(p).ToPoint();
    }

    /// <summary>
    /// Sets mouse down point.
    /// </summary>
    /// <param name="position">
    /// The position.
    /// </param>
    private void SetMouseDownPoint(Point position)
    {
        this.MouseDownPoint = position;

        if (!this.Viewport.FixedRotationPointEnabled && this.Viewport.FindHitsInFrustum(this.MouseDownPoint.ToVector2(), ref hits))
        {
            if (hits.Count > 0)
            {
                MouseDownNearestPoint3D = hits[0].PointHit;
                if (hits[0].ModelHit is Element3D ele)
                {
                    MouseDownNearestModelBoundCenter = ele.BoundsWithTransform.Center;
                }
                else if (hits[0].ModelHit is SceneNode node)
                {
                    MouseDownNearestModelBoundCenter = node.BoundsWithTransform.Center;
                }
            }
        }
        else
        {
            MouseDownNearestModelBoundCenter = null;
            MouseDownNearestPoint3D = null;
        }

        this.MouseDownPoint3D = this.UnProject(this.MouseDownPoint);
    }
}
